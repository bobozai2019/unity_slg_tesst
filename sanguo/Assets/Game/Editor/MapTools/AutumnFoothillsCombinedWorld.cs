using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const string CombinedId = "FourBiomesWorld";
        private const string CombinedScene = "Assets/Game/Scenes/"+CombinedId+".unity";
        private static readonly string[] PaletteLayers = { "Dry","Grass","Road","Rock","Water" };

        private sealed class CombinedRegion
        {
            public readonly BiomeSample sample;
            public readonly Vector2 offset;
            public readonly Material ground;
            public readonly CombinedTile[,] tiles = new CombinedTile[4,5];

            public CombinedRegion(BiomeSample sample,int east,int north)
            {
                this.sample = sample;
                offset = new Vector2(east*WorldBounds.width,north*WorldBounds.height);
                string assets = "Assets/Game/Content/Biomes/"+sample.Id;
                ground = AssetDatabase.LoadAssetAtPath<Material>(assets+"/Foothills.mat");
                for (int z=0;z<5;z++)
                    for (int x=0;x<4;x++)
                    {
                        string key = x==1 && z==2 ? "Center" : $"tile-{x}-{z}";
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assets+"/World/"+key+"/Tile.prefab");
                        if (!prefab) throw new InvalidOperationException("Missing source tile "+sample.Id+"/"+key);
                        Vector2 min = WorldBounds.min+offset+new Vector2(x*MapSize,z*MapDepth);
                        tiles[x,z] = new CombinedTile(prefab,new Rect(min,new Vector2(MapSize,MapDepth)),offset);
                    }
            }

            public CombinedTile TileAt(Vector2 point)
            {
                Vector2 local = point-offset-WorldBounds.min;
                int x = Mathf.Clamp(Mathf.FloorToInt(local.x/MapSize),0,3);
                int z = Mathf.Clamp(Mathf.FloorToInt(local.y/MapDepth),0,4);
                return tiles[x,z];
            }
        }

        private sealed class CombinedTile
        {
            public readonly GameObject prefab;
            public readonly Rect bounds;
            public readonly Vector2 offset;
            public readonly Mesh groundMesh;
            public readonly Material groundMaterial;
            public readonly Texture2D control,dressing;
            private float[] xs,zs;
            private Vector3[] grid;
            private List<int>[] adaptiveCells;
            private int[] adaptiveTriangles;

            public CombinedTile(GameObject prefab,Rect bounds,Vector2 offset)
            {
                this.prefab = prefab;
                this.bounds = bounds;
                this.offset = offset;
                var renderer = prefab.GetComponentsInChildren<MeshRenderer>(true).Single(r=>
                {
                    string name = r.GetComponent<MeshFilter>().sharedMesh.name;
                    return name=="Terrain" || name=="Foothills";
                });
                groundMaterial = renderer.sharedMaterial;
                groundMesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                control = (Texture2D)groundMaterial.GetTexture("_Control");
                dressing = (Texture2D)groundMaterial.GetTexture("_Dressing");
            }

            public Vector2 UV(Vector2 point) => new Vector2(Mathf.Clamp01((point.x-bounds.xMin)/MapSize),
                Mathf.Clamp01((point.y-bounds.yMin)/MapDepth));

            public void OpenGrid()
            {
                if (grid!=null) return;
                grid = groundMesh.vertices;
                int stride = Array.FindIndex(grid, point=>point.z!=grid[0].z);
                if (stride<2 || grid.Length%stride!=0)
                    throw new InvalidOperationException("Transition needs a rectangular edge grid: "+AssetDatabase.GetAssetPath(groundMesh));
                xs = grid.Take(stride).Select(point=>point.x+offset.x).ToArray();
                zs = Enumerable.Range(0,grid.Length/stride).Select(i=>grid[i*stride].z+offset.y).ToArray();
            }

            public IEnumerable<float> Axis(bool horizontal)
            {
                OpenGrid();
                return horizontal ? xs.Select(x=>x-bounds.xMin) : zs.Select(z=>z-bounds.yMin);
            }

            public float Height(Vector2 point)
            {
                if (groundMesh.name=="Foothills") return HeightOnAdaptiveTerrain(point);
                OpenGrid();
                int x=Lower(xs,point.x), z=Lower(zs,point.y), stride=xs.Length;
                float u=Mathf.InverseLerp(xs[x],xs[x+1],point.x);
                float v=Mathf.InverseLerp(zs[z],zs[z+1],point.y);
                float a=grid[z*stride+x].y, b=grid[(z+1)*stride+x].y;
                float c=grid[z*stride+x+1].y, d=grid[(z+1)*stride+x+1].y;
                return u+v<=1f ? a+(c-a)*u+(b-a)*v : d+(b-d)*(1f-u)+(c-d)*(1f-v);
            }

            private int AdaptiveCell(Vector2 point)
            {
                Vector2 uv = UV(point);
                int x = Mathf.Min(AdaptiveCoarseSteps-1,(int)(uv.x*AdaptiveCoarseSteps));
                int z = Mathf.Min(AdaptiveCoarseSteps-1,(int)(uv.y*AdaptiveCoarseSteps));
                return z*AdaptiveCoarseSteps+x;
            }

            private float HeightOnAdaptiveTerrain(Vector2 worldPoint)
            {
                if (adaptiveCells==null)
                {
                    grid = groundMesh.vertices;
                    adaptiveTriangles = groundMesh.triangles;
                    adaptiveCells = new List<int>[AdaptiveCoarseSteps*AdaptiveCoarseSteps];
                    for (int i=0;i<adaptiveTriangles.Length;i+=3)
                    {
                        Vector3 middle = (grid[adaptiveTriangles[i]]+grid[adaptiveTriangles[i+1]]+
                            grid[adaptiveTriangles[i+2]])/3f;
                        int cell = AdaptiveCell(new Vector2(middle.x,middle.z)+offset);
                        (adaptiveCells[cell] ??= new List<int>(4)).Add(i);
                    }
                }
                var clamped = new Vector2(Mathf.Clamp(worldPoint.x,bounds.xMin,bounds.xMax),
                    Mathf.Clamp(worldPoint.y,bounds.yMin,bounds.yMax));
                Vector2 point = clamped-offset;
                foreach (int triangle in adaptiveCells[AdaptiveCell(clamped)])
                {
                    Vector3 a = grid[adaptiveTriangles[triangle]];
                    Vector3 b = grid[adaptiveTriangles[triangle+1]]-a;
                    Vector3 c = grid[adaptiveTriangles[triangle+2]]-a;
                    float x = point.x-a.x, z = point.y-a.z;
                    float area = b.x*c.z-b.z*c.x;
                    float u = (x*c.z-z*c.x)/area;
                    float v = (b.x*z-b.z*x)/area;
                    if (u>=-.0002f && v>=-.0002f && u+v<=1.0002f)
                        return a.y+b.y*u+c.y*v;
                }
                throw new InvalidOperationException("Missing adaptive triangle at "+worldPoint);
            }

            private static int Lower(float[] axis,float value)
            {
                int found = Array.BinarySearch(axis,value);
                return Mathf.Clamp(found>=0 ? found : ~found-1,0,axis.Length-2);
            }
        }

        [MenuItem("Sanguo/Map Workshop/Join Four Biomes")]
        public static void BuildCombinedBiomeWorld()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            GenerateCombinedBiomeWorld(null);
        }

        public static void BuildCombinedBiomePreview()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Set SANGUO_COMBINED_BIOME_WEB.");
            GenerateCombinedBiomeWorld(output);
        }

        private static void GenerateCombinedBiomeWorld(string webOutput)
        {
            var sources = new[] { Bamboo,RedOasis,RiceCountry,SnowPass };
            foreach (BiomeSample profile in sources)
                if (!AssetDatabase.LoadAssetAtPath<SceneAsset>($"Assets/Game/Scenes/{profile.Id}World.unity"))
                    BuildExpandedBiome(profile,null);
            var regions = sources.Select((source,index)=>new CombinedRegion(source,index%2,index/2)).ToArray();
            var landscape = new CombinedLandscape(regions);
            string folder = EnsureWorldFolder("Assets/Game/Content/Biomes",CombinedId);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            var definitions = new List<BiomeWorldStreaming.Tile>(80);
            var builds = new List<AssetBundleBuild>(81);
            var paletteMaterial = new Material(regions[0].ground.shader);
            Texture2D brush = LoadPaintedDetail();
            paletteMaterial.SetTexture("_PaintedDetail",brush);
            string palettePath = folder+"/Palette.mat";
            paletteMaterial = PersistWorldAsset(paletteMaterial,palettePath);
            builds.Add(WorldPalette(palettePath));

            for (int z=0;z<10;z++)
                for (int x=0;x<8;x++)
                {
                    CombinedRegion region = regions[x/4+z/5*2];
                    CombinedTile source = region.tiles[x%4,z%5];
                    bool seam = x==3 || x==4 || z==4 || z==5;
                    string key = $"tile-{x}-{z}";
                    string tileFolder = EnsureWorldFolder(folder,key);
                    string original = ComposeTile(source,landscape,seam,tileFolder);
                    string path = BakeLandscapePrefab(region.sample,source,landscape,original);
                    var resource = new BundleResourceDefinition { key=key,relativeFile=key+".bundle",assetName=path.ToLowerInvariant() };
                    definitions.Add(new BiomeWorldStreaming.Tile { bounds=source.bounds,prefabPath=path,resource=resource });
                    builds.Add(new AssetBundleBuild { assetBundleName=resource.relativeFile,assetNames=new[] { path } });
                }
            AssetDatabase.SaveAssets();
            var palette = new BundleResourceDefinition { key="palette",relativeFile=SharedBundle,
                assetName=palettePath.ToLowerInvariant() };
            string staging = null;
            if (webOutput!=null)
            {
                staging = Path.GetFullPath(Path.Combine(Application.dataPath,"../../.tmp/biome-world-bundles",CombinedId));
                Directory.CreateDirectory(staging);
                var manifest = BuildPipeline.BuildAssetBundles(staging,builds.ToArray(),
                    BuildAssetBundleOptions.ChunkBasedCompression|BuildAssetBundleOptions.StrictMode,BuildTarget.WebGL);
                if (!manifest) throw new InvalidOperationException("Combined terrain bundle build failed.");
                DescribeBundle(palette,staging);
                foreach (var tile in definitions)
                {
                    DescribeBundle(tile.resource,staging);
                    var deps = manifest.GetAllDependencies(tile.resource.relativeFile);
                    if (deps.Length!=1 || deps[0]!=SharedBundle)
                        throw new InvalidOperationException("Unexpected combined tile dependencies: "+tile.resource.relativeFile);
                }
            }

            Camera camera = new GameObject("Portrait Camera",typeof(Camera),typeof(AutumnFoothillsCamera),
                typeof(BiomeWorldStreaming)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.55f,.58f,.43f);
            camera.orthographic = true;
            camera.orthographicSize = 59f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            var aim = new Vector3(WorldBounds.xMax-3f,1.1f,WorldBounds.yMax-2f);
            camera.transform.position = aim+new Vector3(29f,46.9f,-44f)*1.50f;
            camera.transform.LookAt(aim);
            var bounds = new Rect(WorldBounds.min,new Vector2(WorldBounds.width*2f,WorldBounds.height*2f));
            var streaming = camera.GetComponent<BiomeWorldStreaming>();
            streaming.Configure(bounds,definitions.ToArray(),palette);
            streaming.ConfigureOverview(BakeWorldOverview(folder,bounds,definitions));
            AttachPlayerCity(camera);
            if (!EditorSceneManager.SaveScene(scene,CombinedScene)) throw new IOException("Could not save "+CombinedScene);
            if (webOutput!=null)
                BuildExpandedPlayer(webOutput,CombinedScene,builds.Select(build=>Path.Combine(staging,build.assetBundleName)),fastStart:true);
        }

        private static string ComposeTile(CombinedTile source,CombinedLandscape landscape,bool seam,string folder)
        {
            var root = (GameObject)PrefabUtility.InstantiatePrefab(source.prefab);
            PrefabUtility.UnpackPrefabInstance(root,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
            root.transform.position = new Vector3(source.offset.x,0,source.offset.y);
            var ground = new Material(source.groundMaterial);
            ground.SetVector("_BiomeOrigin",new Vector4(source.offset.x,source.offset.y,0f,0f));
            if (seam)
            {
                landscape.ComposeSplats(source.bounds,out Texture2D control,out Texture2D dressing);
                ground.SetTexture("_Control",PersistWorldAsset(control,folder+"/Weights.asset"));
                ground.SetTexture("_Dressing",PersistWorldAsset(dressing,folder+"/Dressing.asset"));
                ground.SetFloat("_MergedWorld",1f);
                landscape.SetPalette(ground);
            }
            else
            {
                ground.SetTexture("_Control",PersistWorldAsset(RenderOnlySplat(source.control),folder+"/Weights.asset"));
                ground.SetTexture("_Dressing",PersistWorldAsset(RenderOnlySplat(source.dressing),folder+"/Dressing.asset"));
            }
            ground = PersistWorldAsset(ground,folder+"/Ground.mat");
            int order = 0;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter.sharedMesh==source.groundMesh)
                {
                    renderer.sharedMaterial = ground;
                    if (seam) filter.sharedMesh = PersistWorldAsset(landscape.ComposeTerrain(source),folder+"/Terrain.asset");
                }
                else if (seam)
                {
                    Mesh warped = landscape.FollowGround(filter.sharedMesh,source);
                    filter.sharedMesh = PersistWorldAsset(warped,folder+$"/Prop-{order++}.asset");
                }
            }
            return SaveWorldPrefab(root,folder);
        }

        private static Texture2D RenderOnlySplat(Texture2D source)
        {
            var copy = new Texture2D(source.width,source.height,TextureFormat.RGBA32,false,true)
            {
                name=source.name,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
            };
            copy.SetPixels32(source.GetPixels32());
            copy.Apply(false,true);
            return copy;
        }
    }
}
