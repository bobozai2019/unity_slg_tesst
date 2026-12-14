using System;
using System.Collections.Generic;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Streaming;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Presentation
{
    public static class WallFormation
    {
        public static bool Narrow(NavigationSurface area) => area!=null && area.role!=SurfaceRole.Ground &&
            !area.surfaceId.EndsWith(":top",StringComparison.Ordinal);

        public static Vector3 Foot(NavigationSurface area, Vector3 anchor, int slot, int count)
        {
            var ring=area.walkPolygonUV;
            Vector2 along=area.heightModel.slopeUV.normalized;
            if (along==Vector2.zero) along=(ring[1]-ring[0]).normalized;
            Vector2 side=Vector2.Perpendicular(along);
            int n=Mathf.Min(count,8);
            int columns=(n+1)/2;
            Vector2 delta=along*((slot%columns-(columns-1)*.5f)*.52f)+side*(n==1 ? 0 : slot<columns ? -.23f : .23f);
            for(int i=0;i<5;i++)
            {
                Vector2 p=(Vector2)anchor+delta;
                if(NavGeometry.Contains(ring,p)) return new Vector3(p.x,p.y,area.heightModel.At(p));
                delta*=.5f;
            }
            return anchor;
        }
    }

    public sealed class FrontierView : IDisposable
    {
        private const string ArtPath = "FourBiomesFrontier/";
        // Only use the authored set on the corresponding geometry. Larger cities, rotated
        // gates and custom ramps still derive their visible geometry from the live plan.
        private static readonly string BaseLayout = new SystemCityGeometry(new SystemCityPlan()).Signature;
        private static readonly string CityLayout = new SystemCityGeometry(new SystemCityPlan
        {
            center = new HexCoord(58, 571), revision = 2, horizontalScale = 2,
            innerRadius = 8, wallRings = 2, gateSide = 0, gateWidth = 2.4f, gateFraction = .5f,
            stairLength = 5.6f, stairWidth = 2, stairShift = .65f, hallRotation = 0
        }).Signature;
        private static readonly string RidgeLayout = new TerraceGeometry(new TerracePlan
        {
            rotation = 30, height = 3, length = 6, width = 3, offset = .5f
        }).Signature;
        private readonly Material paint;
        private readonly GameObject root, door;
        private readonly List<Mesh> owned=new();
        private readonly LocalBattleArena terrain;
        private readonly string gate;
        private readonly List<(string gate, GameObject door, Material material)> regional = new();
        private readonly BiomeWorldStreaming world;
        public int MeshCount => owned.Count;
        public bool Closed => door.activeSelf;
        public bool Visible => root.activeSelf;
        public int VertexCount { get; private set; }

        public FrontierView(LocalBattleArena arena, SystemCityGeometry city,TerraceGeometry ridge, Shader shader,
            BiomeWorldStreaming streaming = null)
        {
            terrain=arena;
            world=streaming;
            root=new GameObject("Frontier and ridge");
            try
            {
                var passage=city.Parts.Find(p=>p.Kind==RegionKind.Passage);
                gate=passage.Id;
                if ((city.Signature == CityLayout || city.Signature == BaseLayout) && ridge.Signature == RidgeLayout)
                {
                    var meshes = Resources.LoadAll<Mesh>(ArtPath + "Frontier");
                    var atlas = Resources.Load<Texture2D>(ArtPath + "FrontierPaint");
                    var surface = Resources.Load<Shader>(ArtPath + "Frontier");
                    if (!atlas || !surface) throw new InvalidOperationException("Missing FourBiomesFrontier artwork");
                    paint = new Material(surface) { mainTexture = atlas, renderQueue = 2470 };
                    Project(meshes, "Citadel", city.Center, city.HorizontalScale);
                    Project(meshes, "Terrace", ridge.Center);
                    door = Project(meshes, "Door", city.Center, city.HorizontalScale);
                }
                else
                {
                    paint = new Material(shader) { renderQueue = 2470 };
                    paint.SetFloat("_Mode", 5);
                    Create("Citadel", city.Parts, false);
                    Create("Terrace", ridge.Parts, false);
                    door = Create("Door", new[] { passage }, true);
                }
                door.SetActive(false);
                if (arena.systemCities != null)
                    for (int i = 1; i < arena.systemCities.Length; i++)
                        AddRegion(arena.systemCities[i]);
                float radius=0;
                foreach(var part in city.Parts)
                    foreach(var p in part.Polygon) radius=Mathf.Max(radius,Vector2.Distance(city.Center,p));
                Shader.SetGlobalVector("_FrontierSite",new Vector4(city.Center.x,city.Center.y,radius+2,1));
                Shader.SetGlobalVector("_RidgeSite",new Vector4(ridge.Center.x,ridge.Center.y,11.5f,1));
                // The portrait camera looks north. Keep a low canopy just in front of the ramp.
                string southId = ridge.Id + ":south";
                var south = ridge.Edges.Find(edge => edge.From == southId && edge.To == "ground");
                float width = Vector2.Distance(south.A, south.B);
                Vector2 apron = (south.A + south.B) * .5f + Vector2.down * (.75f * width);
                Vector3 ground = terrain.World(apron.x - terrain.OriginX, apron.y - terrain.OriginZ);
                Shader.SetGlobalVector("_RidgeApron", new Vector4(ground.x, ground.y, ground.z, width));
            }
            catch { Dispose(); throw; }
        }

        private void AddRegion(SystemCityGeometry city)
        {
            string key = city.Art;
            var meshes = Resources.LoadAll<Mesh>(ArtPath + key);
            var atlas = Resources.Load<Texture2D>(ArtPath + key + "Paint");
            var shader = Resources.Load<Shader>(ArtPath + "Frontier");
            if (!atlas || !shader || meshes.Length != 2)
                throw new InvalidOperationException($"Missing regional artwork {key}");
            var material = new Material(shader) { mainTexture = atlas, renderQueue = 2470 };
            try
            {
                var body = Project(meshes, "Citadel", city.Center, city.HorizontalScale, material);
                var panel = Project(meshes, "Door", city.Center, city.HorizontalScale, material);
                body.name = "Citadel " + key;
                panel.name = "Door " + key;
                panel.SetActive(false);
                var passage = city.Parts.Find(p => p.Kind == RegionKind.Passage);
                if (world)
                {
                    float radius = 0;
                    foreach (var part in city.Parts)
                        foreach (var p in part.Polygon)
                            radius = Mathf.Max(radius, Vector2.Distance(city.Center, p));
                    world.SetFortressClearing(city.Center, radius + 2);
                }
                regional.Add((passage.Id, panel, material));
            }
            catch
            {
                Release(material);
                throw;
            }
        }

        public void Show(bool visible,SurfaceNavigator nav)
        {
            if(root.activeSelf!=visible) root.SetActive(visible);
            bool shut=nav!=null && nav.State.gates.TryGetValue(gate,out var state) && state.status==GateStatus.Closed;
            if(shut!=door.activeSelf) door.SetActive(shut);
            foreach (var region in regional)
            {
                bool closed = nav != null && nav.State.gates.TryGetValue(region.gate, out var other) &&
                    other.status == GateStatus.Closed;
                if (closed != region.door.activeSelf) region.door.SetActive(closed);
            }
        }

        private GameObject Project(Mesh[] meshes, string name, Vector2 center, float scale = 1, Material material = null)
        {
            Mesh source = Array.Find(meshes, item => item.name == name);
            if (!source || !source.isReadable)
                throw new InvalidOperationException($"Missing or unreadable frontier mesh {name}. Run Sanguo/Art/Prepare Frontier.");
            var mesh = Object.Instantiate(source);
            owned.Add(mesh);
            mesh.name = name;
            Vector3[] points = mesh.vertices;
            for (int i = 0; i < points.Length; i++)
            {
                // The FBX root has a half turn around Y. We load the submesh directly.
                Vector3 p = points[i];
                points[i] = terrain.World(center.x - terrain.OriginX - p.x * scale, center.y - terrain.OriginZ - p.z * scale)
                            + Vector3.up * p.y;
            }
            mesh.vertices = points;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return Bind(mesh, material);
        }

        private GameObject Create(string name,IEnumerable<CityPart> parts,bool panel)
        {
            var vertices=new List<Vector3>();
            var colors=new List<Color>();
            var indices=new List<int>();
            void Tri(Vector3 a,Vector3 b,Vector3 c,Color tint)
            {
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-9f) return;
                for(int i=0;i<3;i++) { indices.Add(vertices.Count); vertices.Add(i==0?a:i==1?b:c); colors.Add(tint); }
            }
            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color tint)
            {
                Tri(a,b,c,tint);
                Tri(a,c,d,tint);
            }
            Vector3 Point(Vector2 p,float h) => terrain.World(p.x-terrain.OriginX,p.y-terrain.OriginZ)+Vector3.up*h;
            Color stone=new(.47f,.39f,.32f), cap=new(.92f,.78f,.55f), gold=new(1,.67f,.19f),
                wood=new(.61f,.14f,.06f), jade=new(.08f,.31f,.32f), moss=new(.53f,.67f,.29f);
            foreach(var part in parts)
            {
                var ring=part.Polygon;
                int n=ring.Length;
                bool passage=part.Kind==RegionKind.Passage;
                bool tower=passage || part.Id.Contains(":pier-") || part.Id.Contains(":hall-");
                bool wall=part.Kind==RegionKind.Wall;
                bool slope=part.Kind==RegionKind.Stair || part.Kind==RegionKind.Ramp;
                Color top=panel ? wood : tower ? jade : part.Kind==RegionKind.Plateau ? moss :
                    part.Id.EndsWith(":rock",StringComparison.Ordinal) ? stone : cap;
                Vector3 High(Vector2 p) => Point(p,panel ? 3.5f : passage ? 5 : part.Height(p));
                Vector3 Low(Vector2 p) => Point(p,passage && !panel ? 3.5f : -.15f);
                Vector2 center=default;
                foreach(var q in ring) center+=q/n;
                for(int i=0;i<n;i++)
                {
                    Vector2 a=ring[i], b=ring[(i+1)%n];
                    var u=High(a);
                    var v=High(b);
                    var l=Low(a);
                    var r=Low(b);
                    Tri(High(center),u,v,top);
                    if(passage && !panel) Tri(Low(center),r,l,wood);
                    Face(l,r,v,u,panel ? wood : tower ? new Color(.68f,.26f,.12f) : stone);
                    if(tower || wall)
                    {
                        Vector3 outA=.012f*(u-High(center)).normalized;
                        Vector3 outB=.012f*(v-High(center)).normalized;
                        Face(u+outA,v+outB,v+outB-Vector3.up*.17f,u+outA-Vector3.up*.17f,tower ? gold : cap);
                    }
                    if(wall && i==2)
                    {
                        int blocks=Mathf.CeilToInt(Vector2.Distance(a,b));
                        for(int j=0;j<blocks;j++)
                        {
                            Vector2 x=Vector2.Lerp(a,b,(j+.12f)/blocks);
                            Vector2 y=Vector2.Lerp(a,b,(j+.70f)/blocks);
                            Vector2 inward=(center-(x+y)*.5f).normalized*.24f;
                            Vector3 A=High(x), B=High(y), C=High(y+inward), D=High(x+inward);
                            Vector3 h=Vector3.up*.34f;
                            Face(A,B,B+h,A+h,stone);
                            Face(C,D,D+h,C+h,stone);
                            Face(A,D,D+h,A+h,stone);
                            Face(B,C,C+h,B+h,stone);
                            Face(A+h,B+h,C+h,D+h,cap);
                        }
                    }
                }
                if(!slope) continue;
                var lift=Vector3.up*.025f;
                for(int j=1;j<14;j++)
                {
                    Vector3 Edge(int start,int end,float t) => High(Vector2.Lerp(ring[start],ring[end],t/14))+lift;
                    Face(Edge(0,3,j),Edge(1,2,j),Edge(1,2,j+.22f),Edge(0,3,j+.22f),stone);
                }
            }
            var mesh=new Mesh { name=name };
            owned.Add(mesh);
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateBounds();
            return Bind(mesh);
        }

        private GameObject Bind(Mesh mesh, Material material = null)
        {
            VertexCount += mesh.vertexCount;
            var go = new GameObject(mesh.name);
            go.transform.SetParent(root.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=material ? material : paint;
            return go;
        }

        private static void Release(Object item)
        {
            if(!item) return;
            if(Application.isPlaying) Object.Destroy(item);
            else Object.DestroyImmediate(item);
        }

        public void Dispose()
        {
            if (world) world.ClearFortressClearings();
            foreach (var region in regional) Release(region.material);
            regional.Clear();
            Shader.SetGlobalVector("_FrontierSite",Vector4.zero);
            Shader.SetGlobalVector("_RidgeSite",Vector4.zero);
            Shader.SetGlobalVector("_RidgeApron", Vector4.zero);
            Release(root);
            foreach(var mesh in owned) Release(mesh);
            owned.Clear();
            Release(paint);
        }
    }
}
