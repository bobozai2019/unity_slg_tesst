using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Sanguo.Editor
{
    public static class BiomeRegionBuilder
    {
        private const string Folder="Assets/Game/Content/Definitions/SystemCity/";
        public const string Catalog=Folder+"FourBiomesNavigation.asset";
        private static FourBiomesGrid grid;
        private static MapDefinition world;
        private static PrebakedNavigationCatalog next;
        private static readonly List<Rect> regions=new();
        private static int cursor;
        public static string Status { get; private set; }="idle";

        [MenuItem("Sanguo/Map/Bake four biomes navigation")]
        public static void StartBake()
        {
            if(next || EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Editor busy");
            var sites=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Shared/PlayerCity/Sites.bytes").bytes;
            var plans=SystemCityRoster.Read(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"Frontier.json").text);
            var cities=Array.ConvertAll(plans, plan => new SystemCityGeometry(plan));
            var ridge=new TerraceGeometry(new TerracePlan());
            var roads=HillRoadBuilder.Find(sites,cities[0],ridge);
            grid=new FourBiomesGrid(sites,cities,ridge,roads);
            var index=new SystemCityIndex(new Sanguo.Presentation.TerrainSiteQuery(sites),
                p=>grid.Land(Mathf.FloorToInt(p.x)-FourBiomesGrid.OffsetX,Mathf.FloorToInt(p.y)-FourBiomesGrid.OffsetZ));
            if (!index.Publish(plans, ridge.Occupied, out string error)) throw new InvalidOperationException(error);
            var arena=LocalBattleArena.FromTerrain(FourBiomesGrid.OffsetX,FourBiomesGrid.OffsetZ,sites);
            arena.systemCities=cities;
            arena.terrace=ridge;
            arena.grid=grid;
            world=arena.Compile();
            next=ScriptableObject.CreateInstance<PrebakedNavigationCatalog>();
            next.hillRoads=roads;
            next.sourceHash=world.sourceHash;
            next.mapId=world.mapId;
            next.compilerVersion=world.compilerVersion;
            next.worldRevision=world.worldRevision;
            next.unityVersion=Application.unityVersion;
            regions.Clear();
            for(int y=0;y<10;y++)
            for(int x=0;x<8;x++)
            {
                var area=FourBiomesGrid.Tile(x,y);
                if(!File.Exists($"Assets/Game/Content/Biomes/FourBiomesWorld/tile-{x}-{y}/Landscape.prefab"))
                    throw new FileNotFoundException($"Missing tile {x},{y}");
                if(x>=3 && x<=4 && y>=4 && y<=5)
                {
                    for(int v=0;v<4;v++)
                    for(int u=0;u<3;u++)
                        regions.Add(new Rect(area.x+44*u,area.y+48*v,44,48));
                }
                else regions.Add(area);
            }
            // A 2x2 terrain cell is centred on even world coordinates. Bake seams
            // on its edges so erosion cannot remove both halves of a narrow pass.
            for (int i=0; i<regions.Count; ++i)
            {
                Rect r = regions[i];
                if (r.xMin>grid.Bounds.xMin) r.xMin++;
                if (r.xMax<grid.Bounds.xMax) r.xMax++;
                if (r.yMin>grid.Bounds.yMin) r.yMin++;
                if (r.yMax<grid.Bounds.yMax) r.yMax++;
                regions[i] = r;
            }
            cursor=0;
            Status="building";
            // Reloading scripts drops the update callback and all staged regions.
            EditorApplication.LockReloadAssemblies();
            EditorApplication.update+=Advance;
        }

        private static void Advance()
        {
            try
            {
                if(cursor<regions.Count)
                {
                    Status=$"building {cursor}/{regions.Count}";
                    Bake(regions[cursor++]);
                    return;
                }
                for(int i=0;i<regions.Count;i++)
                for(int j=0;j<regions.Count;j++)
                {
                    Rect a=regions[i], b=regions[j];
                    if(a.xMax==b.xMin) Edge(true,(int)b.xMin,(int)Mathf.Max(a.yMin,b.yMin),(int)Mathf.Min(a.yMax,b.yMax));
                    if(a.yMax==b.yMin) Edge(false,(int)b.yMin,(int)Mathf.Max(a.xMin,b.xMin),(int)Mathf.Min(a.xMax,b.xMax));
                }
                next.Validate(world,.5f,"land");
                var previous=AssetDatabase.LoadAssetAtPath<PrebakedNavigationCatalog>(Catalog);
                if(previous)
                {
                    // Existing sub-assets keep their local IDs. Register additional wall and
                    // stair surfaces in the same catalog before publishing the new index.
                    var slots = previous.data.Concat(AssetDatabase.LoadAllAssetsAtPath(Catalog)
                        .OfType<UnityEngine.AI.NavMeshData>().Where(asset => !previous.data.Contains(asset))).ToArray();
                    for(int i=slots.Length;i<next.data.Count;i++)
                        AssetDatabase.AddObjectToAsset(next.data[i],previous);
                    for(int i=0;i<slots.Length;i++)
                    {
                        // A simpler polygon may retire whole surfaces. Free their data but
                        // retain empty sub-asset slots for the next expansion of the catalog.
                        bool used = i < next.data.Count;
                        var generated = used ? next.data[i] : new UnityEngine.AI.NavMeshData { name = "Unused navigation slot" };
                        EditorUtility.CopySerialized(generated,slots[i]);
                        Object.DestroyImmediate(generated);
                        if (used) next.data[i]=slots[i];
                        EditorUtility.SetDirty(slots[i]);
                    }
                    EditorUtility.CopySerialized(next,previous);
                    EditorUtility.SetDirty(previous);
                }
                else
                {
                    AssetDatabase.CreateAsset(next,Catalog);
                    foreach(var data in next.data) AssetDatabase.AddObjectToAsset(data,next);
                    EditorUtility.SetDirty(next);
                }
                AssetDatabase.SaveAssets();
                Status=$"ready {next.regions.Count} regions, {next.regionLinks.Count} links, {next.data.Count} meshes";
                Finish();
            }
            catch(Exception ex)
            {
                Status="failed "+cursor+" "+ex;
                if (next) Finish();
            }
        }

        private static void Finish()
        {
            EditorApplication.update-=Advance;
            try
            {
                if(next && !AssetDatabase.Contains(next))
                {
                    foreach(var item in next.data) if(item && !AssetDatabase.Contains(item)) Object.DestroyImmediate(item);
                    Object.DestroyImmediate(next);
                }
                Object.DestroyImmediate(world);
            }
            finally
            {
                next=null;
                grid=null;
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        private static void Bake(Rect bounds)
        {
            var local=ScriptableObject.CreateInstance<MapDefinition>();
            try
            {
                local.mapId=$"biome-{bounds.xMin}-{bounds.yMin}";
                local.boundsUV=bounds;
                local.singleLayer=true;
                local.terrainCells.AddRange(grid.Region(bounds));
                if(local.terrainCells.TrueForAll(c=>c.terrain==TerrainKind.Water)) return;
                local.surfaces.Add(new NavigationSurface{surfaceId="ground",walkPolygonUV=MapCompiler.Rectangle(bounds)});
                foreach(var s in world.surfaces)
                    if(s.surfaceId!="ground" && bounds.Contains(MapCompiler.PolygonBounds(s.walkPolygonUV).center))
                        local.surfaces.Add(s);
                local.obstacles.AddRange(world.obstacles.Where(o=>bounds.Overlaps(MapCompiler.PolygonBounds(o.polygonUV))));
                using var bake=new UnityNavMeshWorld(local);
                var record=new PrebakedRegionRecord { regionId=local.mapId,boundsUV=bounds,firstData=next.data.Count,
                    surfaceIds=local.surfaces.Select(s=>s.surfaceId).ToList(),dataCount=bake.BakeData.Count };
                next.regions.Add(record);
                foreach(var data in bake.BakeData) next.data.Add(Object.Instantiate(data));
            }
            finally { Object.DestroyImmediate(local); }
        }

        private static void Edge(bool vertical,int boundary,int low,int high)
        {
            int start=-1;
            bool open=false;
            for(int j=low;j<=high;j++)
            {
                bool land=j<high;
                for(int delta=-2;delta<2 && land;delta++)
                    land=vertical ? grid.Land(boundary+delta,j) : grid.Land(j,boundary+delta);
                if(land && !open) { start=j; open=true; }
                if(land || !open) continue;
                open=false;
                if(j-start<2) continue;
                float mid=(j+start)*.5f;
                Vector3 p=vertical ? new Vector3(boundary,mid) : new Vector3(mid,boundary);
                // A 0.8 offset can land exactly on a native 6.4-unit tile edge,
                // where Unity reports a valid wide link but no complete crossing.
                // Use the centre of each adjacent 2x2 cell within the checked strip.
                var step=vertical ? Vector3.right : Vector3.up;
                next.regionLinks.Add(new PrebakedRegionLink { portalId="seam:"+next.regionLinks.Count,
                    fromUVH=p-step,toUVH=p+step,width=j-start });
            }
        }
    }
}
