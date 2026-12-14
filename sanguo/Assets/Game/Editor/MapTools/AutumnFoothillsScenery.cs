using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private readonly struct TreePlacement
        {
            public readonly Vector2 Point;
            public readonly float Height;
            public readonly float Rotation;
            public readonly int ColorIndex;

            public TreePlacement(Vector2 point, float height, float rotation, int colorIndex)
            {
                Point = point;
                Height = height;
                Rotation = rotation;
                ColorIndex = colorIndex;
            }
        }

        private static readonly Color[] Leaves =
        {
            new Color(.23f,.36f,.29f).linear,
            new Color(.35f,.46f,.32f).linear,
            new Color(.75f,.52f,.19f).linear,
            new Color(.84f,.64f,.24f).linear,
            new Color(.66f,.34f,.18f).linear
        };

        private static List<TreePlacement> PlanTrees()
        {
            var random = new System.Random(6619);
            var result = new List<TreePlacement>();
            var groves = new[]
            {
                new Vector4(-6,24,19,7), new Vector4(22,22,13,7),
                new Vector4(-14,-9,6,9), new Vector4(0,14,7,4),
                new Vector4(-12,-36,19,9), new Vector4(25,-28,16,9),
                new Vector4(-37,28,14,16), new Vector4(-31,61,18,12),
                new Vector4(19,77,23,9), new Vector4(52,8,10,19),
                new Vector4(41,-58,14,13), new Vector4(-41,-45,16,19)
            };
            foreach (Vector4 grove in groves)
            {
                for (int i = 0; i < 58; i++)
                {
                    float angle = Range(random,0,Mathf.PI*2);
                    float radius = Mathf.Sqrt(Range(random,0,1));
                    var point = new Vector2(grove.x + Mathf.Cos(angle)*grove.z*radius,
                        grove.y + Mathf.Sin(angle)*grove.w*radius);
                    Color weights = Weights(point.x,point.y);
                    if (weights.g > .22f || weights.b > .28f || weights.a > .49f ||
                        (Mathf.Abs(point.x-7f)<8 && Mathf.Abs(point.y+14f)<8) ||
                        result.Exists(tree => (tree.Point-point).sqrMagnitude < 2.55f))
                        continue;
                    int color = random.Next(7);
                    result.Add(new TreePlacement(point,Range(random,2.6f,6.5f),
                        Range(random,0,Mathf.PI*2),color < 3 ? 0 : color-2));
                }
            }
            return result;
        }

        private static float Range(System.Random random, float from, float to)
            => Mathf.Lerp(from,to,(float)random.NextDouble());

        private static void BakeShadows(List<TreePlacement> trees,Color32[] pixels,int size,
            Mesh grove,Mesh gatehouse,Mesh exposedRock)
        {
            RasterizeCastShadows(grove,pixels,size,85);
            RasterizeCastShadows(gatehouse,pixels,size,92);
            RasterizeCastShadows(exposedRock,pixels,size,79);
            foreach (TreePlacement tree in trees)
            {
                StampShadow(pixels,size,tree.Point,tree.Height*.22f,tree.Height*.19f,.44f,false);
            }
            StampShadow(pixels,size,FortLocation,5.4f,4.3f,.42f,false);
        }

        private static readonly Vector3 SunDirection = new Vector3(-.65f,.82f,.38f).normalized;

        private static void SmoothShadowEdges(Color32[] pixels,int size)
        {
            var alpha = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                alpha[i] = pixels[i].a < 128 ? pixels[i].a : (byte)0;

            for (int z = 1; z < size-1; z++)
                for (int x = 1; x < size-1; x++)
                {
                    int index = z*size+x;
                    if (pixels[index].a >= 128) continue;
                    int axes = alpha[index-1]+alpha[index+1]+alpha[index-size]+alpha[index+size];
                    int corners = alpha[index-size-1]+alpha[index-size+1]+alpha[index+size-1]+alpha[index+size+1];
                    pixels[index].a = (byte)((8*alpha[index]+2*axes+corners+10)/20);
                }
        }

        private static void RasterizeCastShadows(Mesh mesh,Color32[] pixels,int size,byte opacity)
        {
            Vector3[] vertices = mesh.vertices;
            var projected = new Vector2[vertices.Length];
            var cache = new Dictionary<Vector3,Vector2>();
            Vector3 ray = -SunDirection;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 point = vertices[i];
                if (!cache.TryGetValue(point,out Vector2 texel))
                {
                    Vector3 contact = FindTerrainContact(point,ray);
                    texel = new Vector2((contact.x/MapSize+.5f)*size,(contact.z/MapDepth+.5f)*size);
                    cache.Add(point,texel);
                }
                projected[i] = texel;
            }
            int[] indices = mesh.triangles;
            for (int i = 0; i < indices.Length; i += 3)
                RasterizeShadowTriangle(projected[indices[i]],projected[indices[i+1]],projected[indices[i+2]],pixels,size,opacity);
        }

        private static Vector3 FindTerrainContact(Vector3 point,Vector3 ray)
        {
            if (point.y <= Height(point.x,point.z)+.035f) return point;
            float from = 0;
            float to = .50f;
            while (to < 18f)
            {
                Vector3 probe = point+ray*to;
                if (probe.y <= Height(probe.x,probe.z)) break;
                from = to;
                to += .50f;
            }
            for (int i = 0; i < 6; i++)
            {
                float mid = (from+to)*.5f;
                Vector3 probe = point+ray*mid;
                if (probe.y > Height(probe.x,probe.z)) from = mid;
                else to = mid;
            }
            return point+ray*to;
        }

        private static float Edge(Vector2 from,Vector2 to,Vector2 sample)
            => (to.x-from.x)*(sample.y-from.y)-(to.y-from.y)*(sample.x-from.x);

        private static void RasterizeShadowTriangle(Vector2 a,Vector2 b,Vector2 c,Color32[] pixels,int size,byte opacity)
        {
            float orientation = Edge(a,b,c);
            if (Mathf.Abs(orientation)<.002f) return;
            int minX = Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));
            int maxX = Mathf.Min(size-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
            int minZ = Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));
            int maxZ = Mathf.Min(size-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
            float direction = Mathf.Sign(orientation);
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    int index = z*size+x;
                    if (pixels[index].a >= 128 || pixels[index].a >= opacity) continue;
                    var center = new Vector2(x+.5f,z+.5f);
                    if (Edge(a,b,center)*direction >= 0 && Edge(b,c,center)*direction >= 0 && Edge(c,a,center)*direction >= 0)
                        pixels[index].a = opacity;
                }
        }

        private static void StampShadow(Color32[] pixels, int size, Vector2 center, float rx, float rz,
            float opacity, bool diagonal)
        {
            float extent = Mathf.Max(rx,rz);
            int minX = Mathf.Clamp(Mathf.FloorToInt(((center.x-extent)/MapSize+.5f)*size),0,size-1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(((center.x+extent)/MapSize+.5f)*size),0,size-1);
            int minZ = Mathf.Clamp(Mathf.FloorToInt(((center.y-extent)/MapDepth+.5f)*size),0,size-1);
            int maxZ = Mathf.Clamp(Mathf.CeilToInt(((center.y+extent)/MapDepth+.5f)*size),0,size-1);
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    int index = z*size+x;
                    if (pixels[index].a >= 128) continue;
                    float u = ((x+.5f)/size-.5f)*MapSize-center.x;
                    float v = ((z+.5f)/size-.5f)*MapDepth-center.y;
                    if (diagonal) (u,v) = ((u-v)*.7071f,(u+v)*.7071f);
                    float distance = Mathf.Sqrt(u*u/(rx*rx)+v*v/(rz*rz));
                    byte shade = (byte)Mathf.RoundToInt(255*opacity*(1-Curve(.54f,1f,distance)));
                    if (shade > pixels[index].a) pixels[index].a = shade;
                }
        }

        private static Mesh MakeScenery(List<TreePlacement> trees,List<BakedPebble> pebbles)
        {
            var shape = new FacetedMesh();
            var random = new System.Random(72);
            var bark = new Color(.38f,.26f,.17f).linear;
            var stone = new Color(.55f,.54f,.49f).linear;
            foreach (TreePlacement tree in trees)
            {
                float x = tree.Point.x, z = tree.Point.y, h = tree.Height;
                var foot = new Vector3(x, Height(x,z)-.10f,z);
                shape.Ring(foot,h*.029f,h*.015f,h*.38f,5,tree.Rotation,bark);
                Color tint = Leaves[tree.ColorIndex]*Range(random,.81f,1.15f);
                int rings = tree.ColorIndex == 4 ? 3 : 4;
                for (int layer = 0; layer < rings; layer++)
                {
                    float level = (float)layer/rings;
                    float radius = h*Mathf.Lerp(.25f,.075f,level)*Range(random,.83f,1.14f);
                    var basePoint = foot + new Vector3(.18f*layer,h*(.22f+level*.64f),-.06f*layer);
                    shape.Ring(basePoint,radius,radius*.16f,h*.35f,6,tree.Rotation+layer*.42f,tint*(1+level*.24f));
                }
            }
            for (int i = 0; i < 270; i++)
            {
                float z = Range(random,-77,79);
                float x = Range(random,-54,52);
                Color weights = Weights(x,z);
                if (weights.a>.49f || weights.g>.21f || Ridge(x,z)>1.55f && random.NextDouble()>.12)
                    continue;
                float size = Range(random,.26f,1.1f);
                AddPebble(shape,pebbles,new Vector3(x,Height(x,z)-.22f,z),size,size*.49f,size*.75f,
                    Range(random,0,6),stone*Range(random,.76f,1.18f));
            }
            for (int i = 0; i < 18; i++)
            {
                float x = -9 + Range(random,-9,9), z = 6+Range(random,-10,10);
                if (Weights(x,z).g > .20f) continue;
                shape.Ring(new Vector3(x,Height(x,z)-.14f,z),.54f,.27f,.62f,5,Range(random,0,6),stone);
            }
            return shape.ToMesh("AutumnGroves");
        }

        private static Mesh MakeGatehouse()
        {
            var shape = new FacetedMesh();
            var wall = new Color(.72f,.65f,.54f).linear;
            var cap = new Color(.85f,.76f,.62f).linear;
            var wood = new Color(.41f,.25f,.16f).linear;
            var doors = new Color(.48f,.22f,.14f).linear;
            var roof = new Color(.66f,.24f,.15f).linear;
            var tile = new Color(.83f,.49f,.27f).linear;
            Vector2 fort=FortLocation;
            var p = new Vector3(fort.x,Height(fort.x,fort.y),fort.y);

            shape.Box(p+new Vector3(0,-.13f,0),new Vector3(10,.46f,8),wall*.85f);
            shape.Box(p+new Vector3(0,.31f,0),new Vector3(9.15f,.09f,7.2f),cap*.82f);
            foreach (float side in new[] { -1f, 1f })
            {
                shape.Box(p+new Vector3(side*4.55f,.2f,0),new Vector3(.78f,1.45f,7.7f),wall);
                shape.Box(p+new Vector3(side*3.12f,.2f,-3.62f),new Vector3(3.2f,1.45f,.78f),wall);
                foreach (float end in new[] { -1f, 1f })
                {
                    var tower = p+new Vector3(side*4.42f,.18f,end*3.56f);
                    shape.Box(tower,new Vector3(1.45f,2.04f,1.45f),wall);
                    shape.Box(tower+Vector3.up*1.93f,new Vector3(1.67f,.19f,1.67f),cap);
                    shape.Roof(tower+Vector3.up*2.14f,1.95f,1.95f,.65f,roof,tile);
                    if (IsSnow) shape.Roof(tower+Vector3.up*2.19f,1.56f,1.52f,.64f,Pigment(.95f,.92f,.92f),tile);
                }
            }
            shape.Box(p+new Vector3(0,.2f,3.60f),new Vector3(9.55f,1.42f,.78f),wall);
            shape.Box(p+new Vector3(0,.2f,-3.39f),new Vector3(2.26f,1.72f,.39f),doors);
            shape.Box(p+new Vector3(0,1.72f,-3.37f),new Vector3(3f,.33f,.87f),cap);
            shape.Box(p+new Vector3(0,.28f,.63f),new Vector3(5.25f,2.35f,3.45f),wall);
            shape.Box(p+new Vector3(0,2.33f,.63f),new Vector3(5.7f,.24f,3.75f),wood);
            shape.Roof(p+new Vector3(0,2.55f,.63f),6.35f,4.35f,1.25f,roof,tile);
            shape.Box(p+new Vector3(0,3.38f,.63f),new Vector3(3.2f,.64f,2f),wall);
            shape.Roof(p+new Vector3(0,4.02f,.63f),4.22f,2.85f,.94f,roof,tile);
            if (IsSnow)
            {
                var snow=Pigment(.95f,.93f,.94f);
                shape.Roof(p+new Vector3(0,2.90f,.55f),5.8f,2.91f,.98f,snow,snow);
                shape.Roof(p+new Vector3(0,4.28f,.62f),3.75f,1.94f,.75f,snow,snow);
            }
            else if (activeSample!=null)
            {
                foreach(float side in new[] {-1f,1f})
                    for (int i=0;i<17;i++)
                    {
                        shape.Ring(p+new Vector3(side*4.58f,1.37f,-3.1f+i*.38f),.12f,.02f,.74f,5,i*.9f,wood);
                        shape.Ring(p+new Vector3(-4.10f+i*.51f,1.36f,3.58f),.12f,.02f,.74f,5,i*.9f,wood);
                    }
            }
            for (int i = -3; i <= 3; i++)
            {
                shape.Box(p+new Vector3(i*.71f,.48f,-1.13f),new Vector3(.15f,1.7f,.15f),wood);
                shape.Box(p+new Vector3(i*1.06f,1.61f,3.6f),new Vector3(.42f,.31f,.67f),cap);
            }
            return shape.ToMesh("AutumnGatehouse");
        }

        private sealed class FacetedMesh
        {
            private readonly List<Vector3> vertices = new();
            private readonly List<Color> colors = new();
            private readonly List<int> triangles = new();
            private readonly bool sharedFacets;

            public FacetedMesh(bool sharedFacets = false)
            {
                this.sharedFacets = sharedFacets;
            }

            private void Face(Color color, params Vector3[] points)
            {
                Vector3 normal = Vector3.Cross(points[1]-points[0], points[2]-points[0]).normalized;
                Color lit = color*(.59f+.49f*Mathf.Max(0,Vector3.Dot(normal,SunDirection)));
                if (sharedFacets) lit.a = 0f;
                int start = vertices.Count;
                foreach (Vector3 point in points)
                {
                    vertices.Add(point);
                    colors.Add(lit);
                }
                for (int i = 1; i < points.Length-1; i++)
                {
                    triangles.Add(start); triangles.Add(start+i); triangles.Add(start+i+1);
                }
            }

            public void RockFace(Color color,params Vector3[] points) => Face(color,points);

            public void SharedFacet(Color color,params Vector3[] points)
            {
                int start = vertices.Count;
                color.a = 1f;
                foreach (Vector3 point in points)
                {
                    vertices.Add(point);
                    colors.Add(color);
                }
                for (int i=1;i<points.Length-1;i++)
                {
                    triangles.Add(start); triangles.Add(start+i); triangles.Add(start+i+1);
                }
            }

            public void Ribbon(Color color, params Vector3[] points)
            {
                int start = vertices.Count;
                foreach (Vector3 point in points)
                {
                    vertices.Add(point);
                    Color tint = Color.Lerp(color*.60f,color*1.14f,Mathf.Clamp01((point.y-points[0].y)*2.7f));
                    if (sharedFacets) tint.a = 0f;
                    colors.Add(tint);
                }
                for (int i = 1; i < points.Length-1; i++)
                {
                    triangles.Add(start); triangles.Add(start+i); triangles.Add(start+i+1);
                    triangles.Add(start); triangles.Add(start+i+1); triangles.Add(start+i);
                }
            }

            public void Ring(Vector3 origin, float bottom, float top, float height, int sides, float rotation, Color color,
                bool cap = true)
            {
                if (sharedFacets)
                {
                    AddSharedRing(origin,bottom,top,height,sides,rotation,color,cap);
                    return;
                }
                for (int i = 0; i < sides; i++)
                {
                    float a = rotation + i*2*Mathf.PI/sides, b = rotation + (i+1)*2*Mathf.PI/sides;
                    var d0 = new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    var d1 = new Vector3(Mathf.Cos(b),0,Mathf.Sin(b));
                    var upper = origin + Vector3.up*height;
                    Face(color,origin+d0*bottom,upper+d0*top,upper+d1*top,origin+d1*bottom);
                    if (cap) Face(color,upper,upper+d1*top,upper+d0*top);
                }
            }

            private void AddSharedRing(Vector3 origin,float bottom,float top,float height,int sides,float rotation,
                Color color,bool cap)
            {
                int start = vertices.Count;
                color.a = 1f;
                Vector3 upper = origin+Vector3.up*height;
                for (int i=0;i<sides;i++)
                {
                    float angle = rotation+i*2*Mathf.PI/sides;
                    var direction = new Vector3(Mathf.Cos(angle),0f,Mathf.Sin(angle));
                    vertices.Add(origin+direction*bottom);
                    vertices.Add(upper+direction*top);
                    colors.Add(color);
                    colors.Add(color);
                }
                for (int i=0;i<sides;i++)
                {
                    int lower = start+i*2;
                    int next = start+((i+1)%sides)*2;
                    triangles.Add(lower); triangles.Add(lower+1); triangles.Add(next+1);
                    triangles.Add(lower); triangles.Add(next+1); triangles.Add(next);
                }
                if (cap)
                    for (int i=1;i<sides-1;i++)
                    {
                        triangles.Add(start+1); triangles.Add(start+(i+1)*2+1); triangles.Add(start+i*2+1);
                    }
            }

            public void Box(Vector3 bottom, Vector3 size, Color color)
            {
                float x = size.x*.5f, z = size.z*.5f;
                var a = bottom + new Vector3(-x,0,-z);
                var b = bottom + new Vector3(x,0,-z);
                var c = bottom + new Vector3(x,0,z);
                var d = bottom + new Vector3(-x,0,z);
                var h = Vector3.up*size.y;
                Face(color,a,a+h,b+h,b); Face(color,b,b+h,c+h,c);
                Face(color,c,c+h,d+h,d); Face(color,d,d+h,a+h,a);
                Face(color,a+h,d+h,c+h,b+h);
            }

            public void Roof(Vector3 basePoint, float width, float depth, float height, Color color, Color trim)
            {
                float x = width*.5f, z = depth*.5f;
                var a = basePoint + new Vector3(-x,.13f,-z);
                var b = basePoint + new Vector3(x,.13f,-z);
                var c = basePoint + new Vector3(x,.13f,z);
                var d = basePoint + new Vector3(-x,.13f,z);
                var r0 = basePoint + new Vector3(-x*.65f,height,0);
                var r1 = basePoint + new Vector3(x*.65f,height,0);
                Face(color,a,r0,r1,b); Face(color,b,r1,c);
                Face(color,c,r1,r0,d); Face(color,d,r0,a);
                Box(basePoint + new Vector3(0,.035f,-z+.04f),new Vector3(width,.085f,.14f),trim);
                Box(basePoint + new Vector3(0,.035f,z-.04f),new Vector3(width,.085f,.14f),trim);
                Box(basePoint + Vector3.up*(height-.015f),new Vector3(width*.68f,.12f,.14f),trim);
            }

            public Mesh ToMesh(string name)
            {
                if (activeSample!=null) WeldVertices();
                var mesh = new Mesh { name = name, indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles,0);
                if (activeSample==null) mesh.RecalculateNormals();
                return mesh;
            }

            private void WeldVertices()
            {
                var indices = new Dictionary<(Vector3,Color),int>();
                var remap = new int[vertices.Count];
                int count = 0;
                for (int i=0;i<vertices.Count;i++)
                {
                    var key = (vertices[i],colors[i]);
                    if (!indices.TryGetValue(key,out int index))
                    {
                        index = count++;
                        indices.Add(key,index);
                        vertices[index] = key.Item1;
                        colors[index] = key.Item2;
                    }
                    remap[i] = index;
                }
                for (int i=0;i<triangles.Count;i++)
                    triangles[i] = remap[triangles[i]];
                vertices.RemoveRange(count,vertices.Count-count);
                colors.RemoveRange(count,colors.Count-count);
            }
        }
    }
}
