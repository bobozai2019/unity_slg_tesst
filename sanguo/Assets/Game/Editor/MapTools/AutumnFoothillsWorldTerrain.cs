using System;
using System.Collections.Generic;
using System.Linq;
using Sanguo.Streaming;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed class WorldOriginEdges
        {
            private readonly Vector3[][] edges;
            private readonly Texture2D control,dressing;
            public readonly float[] X,Z;

            public WorldOriginEdges(Mesh mesh,Texture2D control,Texture2D dressing)
            {
                this.control = control;
                this.dressing = dressing;
                Vector3[] v = mesh.vertices;
                edges = new[] {
                    v.Where(p=>Mathf.Abs(p.x+MapSize*.5f)<.001f).OrderBy(p=>p.z).ToArray(),
                    v.Where(p=>Mathf.Abs(p.x-MapSize*.5f)<.001f).OrderBy(p=>p.z).ToArray(),
                    v.Where(p=>Mathf.Abs(p.z+MapDepth*.5f)<.001f).OrderBy(p=>p.x).ToArray(),
                    v.Where(p=>Mathf.Abs(p.z-MapDepth*.5f)<.001f).OrderBy(p=>p.x).ToArray()
                };
                X = edges[2].Concat(edges[3]).Select(p=>p.x).Distinct().OrderBy(p=>p).ToArray();
                Z = edges[0].Concat(edges[1]).Select(p=>p.z).Distinct().OrderBy(p=>p).ToArray();
            }

            public static Vector2 Nearest(float x,float z) => new Vector2(Mathf.Clamp(x,-MapSize*.5f,MapSize*.5f),
                Mathf.Clamp(z,-MapDepth*.5f,MapDepth*.5f));

            public float Terrain(Vector2 point)
            {
                bool alongZ = Mathf.Abs(point.x)>=MapSize*.5f-.001f;
                Vector3[] edge = edges[alongZ ? (point.x<0f ? 0 : 1) : (point.y<0f ? 2 : 3)];
                float value = alongZ ? point.y : point.x;
                float Axis(int i) => alongZ ? edge[i].z : edge[i].x;
                int left=0,right=edge.Length-1;
                while (right-left>1)
                {
                    int mid = (left+right)/2;
                    if (Axis(mid)<value) left=mid;
                    else right=mid;
                }
                return Mathf.Lerp(edge[left].y,edge[right].y,Mathf.InverseLerp(Axis(left),Axis(right),value));
            }

            public Color Weights(Vector2 p) => control.GetPixelBilinear(p.x/MapSize+.5f,p.y/MapDepth+.5f);
            public Color Details(Vector2 p) => dressing.GetPixelBilinear(p.x/MapSize+.5f,p.y/MapDepth+.5f);
        }

        private sealed class ExtensionTile
        {
            public readonly Rect bounds;
            public readonly System.Random random;
            public readonly Vector4[] hills = new Vector4[5];
            public readonly WorldOriginEdges seam;

            public ExtensionTile(Rect bounds,WorldOriginEdges seam,int x,int z)
            {
                this.bounds = bounds;
                this.seam = seam;
                random = new System.Random((IsSnow ? 194573 : 61517)+x*8191+z*1031);
                for (int i=0;i<hills.Length;i++)
                {
                    float u = (i%2==0 ? -.25f : .23f)*MapSize+Range(random,-15f,15f);
                    float v = (i/2-1)*MapDepth*.27f+Range(random,-16f,16f);
                    hills[i] = new Vector4(bounds.center.x+u,bounds.center.y+v,Range(random,13f,30f),Range(random,18f,31f));
                }
            }

            private float Interior(float x,float z) => Curve(0f,13f,Mathf.Min(
                Mathf.Min(x-bounds.xMin,bounds.xMax-x),Mathf.Min(z-bounds.yMin,bounds.yMax-z)));

            private static float Road(float x,float z)
            {
                float nearest = Mathf.Min(Mathf.Abs(x-132f-9f*Mathf.Sin(z*.019f)),Mathf.Abs(x-262f-10f*Mathf.Sin(z*.015f)));
                nearest = Mathf.Min(nearest,Mathf.Abs(x+130f+10f*Mathf.Sin(z*.018f)));
                float cross = Mathf.Min(Mathf.Abs(z-170f-11f*Mathf.Sin(x*.025f)),Mathf.Abs(z+173f-12f*Mathf.Sin(x*.022f)));
                return Mathf.Min(BiomeRoadDistance(x,z),Mathf.Min(nearest,cross));
            }

            private float RidgeDistance(float x,float z)
            {
                float nearest = 5f;
                foreach (Vector4 hill in hills) nearest = Mathf.Min(nearest,BiomeRidgeDistance(x,z,hill));
                return nearest;
            }

            public float Terrain(float x,float z)
            {
                float h = Height(x,z);
                float distance = RidgeDistance(x,z);
                float platform = 4.4f*(1-Curve(.62f,.82f,distance)) + 2.2f*(1-Curve(.30f,.46f,distance));
                h += platform*Interior(x,z)*Curve(2.8f,12f,Road(x,z))*Curve(.2f,6f,BiomeShore(x,z));
                Vector2 neighbor = WorldOriginEdges.Nearest(x,z);
                float fromOrigin = Vector2.Distance(neighbor,new Vector2(x,z));
                if (fromOrigin<8f)
                    h += (seam.Terrain(neighbor)-Height(neighbor.x,neighbor.y))*(1-Curve(0f,8f,fromOrigin));
                return h;
            }

            public Color Paint(float x,float z)
            {
                Color color = Weights(x,z);
                float d = Road(x,z);
                float width = 1.9f+(Noise(x*.35f,z*.46f)-.5f)*.75f;
                float track = .15f*(1-Curve(.07f,.36f,Mathf.Abs(d-width*.45f)));
                color.g = Mathf.Max(color.g,(.74f+track)*(1-Curve(width*.45f,width*1.23f,d)));
                float ridge = RidgeDistance(x,z);
                float outer = Curve(.59f,.65f,ridge)*(1-Curve(.79f,.90f,ridge));
                float inner = Curve(.27f,.33f,ridge)*(1-Curve(.44f,.53f,ridge));
                color.b = Mathf.Max(color.b,Mathf.Max(outer,inner)*Interior(x,z)*Curve(3f,12f,d)*
                    Curve(1.2f,7f,BiomeShore(x,z)));
                color.a = 0f;
                return color;
            }

            public bool Place(Vector2 point)
            {
                Color paint = Paint(point.x,point.y);
                return paint.g<.21f && paint.b<.40f && BiomeShore(point.x,point.y)>.35f;
            }
        }

        private static string BuildExtensionPrefab(string folder,Rect bounds,WorldOriginEdges seam,
            Material groundReference,Material groveReference,int x,int z)
        {
            var tile = new ExtensionTile(bounds,seam,x,z);
            var root = new GameObject($"Region {x},{z}");
            var shape = new FacetedMesh(sharedFacets:true);
            var cover = new FacetedMesh(sharedFacets:true);
            var distant = new FacetedMesh(sharedFacets:true);
            var trees = new List<TreePlacement>();
            var pebbles = new List<BakedPebble>();
            PlanExtensionScenery(tile,shape,cover,distant,trees,pebbles);
            MakeExtensionSplats(tile,trees,pebbles,out Texture2D control,out Texture2D dressing);
            var material = new Material(groundReference);
            material.SetTexture("_Control",PersistWorldAsset(control,folder+"/Weights.asset"));
            material.SetTexture("_Dressing",PersistWorldAsset(dressing,folder+"/Dressing.asset"));
            AddWorldMesh(root.transform,MakeExtensionGround(tile),PersistWorldAsset(material,folder+"/Ground.mat"),folder);
            Renderer near = AddWorldMesh(root.transform,shape.ToMesh("Scenery"),groveReference,folder);
            Renderer far = AddWorldMesh(root.transform,distant.ToMesh("Distant scenery"),groveReference,folder);
            Renderer details = AddWorldMesh(root.transform,cover.ToMesh("Understory"),groveReference,folder);
            root.AddComponent<BiomeTileLod>().Configure(near,far,details);
            return SaveWorldPrefab(root,folder);
        }

        private static Mesh MakeExtensionGround(ExtensionTile tile)
        {
            float[] xs = tile.seam.X,zs = tile.seam.Z;
            int width = xs.Length, depth = zs.Length;
            var vertices = new Vector3[width*depth];
            var uv = new Vector2[vertices.Length];
            var indices = new List<int>((width-1)*(depth-1)*6);
            for (int iz=0;iz<depth;iz++)
                for (int ix=0;ix<width;ix++)
                {
                    float worldX = tile.bounds.center.x+xs[ix],worldZ = tile.bounds.center.y+zs[iz];
                    int i = iz*width+ix;
                    vertices[i] = new Vector3(worldX,tile.Terrain(worldX,worldZ),worldZ);
                    uv[i] = new Vector2(xs[ix]/MapSize+.5f,zs[iz]/MapDepth+.5f);
                    if (ix==width-1 || iz==depth-1) continue;
                    indices.Add(i); indices.Add(i+width); indices.Add(i+1);
                    indices.Add(i+1); indices.Add(i+width); indices.Add(i+width+1);
                }
            var mesh = new Mesh { name="Terrain",vertices=vertices,uv=uv,triangles=indices.ToArray() };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static void PlanExtensionScenery(ExtensionTile tile,FacetedMesh shape,FacetedMesh cover,FacetedMesh distant,
            List<TreePlacement> trees,List<BakedPebble> pebbles)
        {
            System.Random random = tile.random;
            Rect bounds = tile.bounds;
            float hMin = IsSnow ? 2.55f : 3.48f;
            float hMax = IsSnow ? 5.8f : 6.5f;
            // The noise field continues across tile edges and each tile owns its objects.
            for (int i=0;i<(IsOasis ? 130 : IsRiceCountry ? 560 : IsSnow ? 470 : 800);i++)
            {
                var p = new Vector2(Range(random,bounds.xMin+5f,bounds.xMax-5f),Range(random,bounds.yMin+5f,bounds.yMax-5f));
                float habitat = Noise(p.x*.029f,p.y*.027f)*.72f+Noise(p.x*.077f,p.y*.081f)*.28f;
                if (habitat<(IsSnow ? .57f : .50f) || !tile.Place(p) || trees.Exists(tree=>(tree.Point-p).sqrMagnitude<6.8f))
                    continue;
                var tree = new TreePlacement(p,Range(random,hMin,hMax),Range(random,0f,Mathf.PI*2f),random.Next(5));
                trees.Add(tree);
                float height = tile.Terrain(p.x,p.y);
                AddBiomeTree(shape,random,tree,height);
                AddDistantBiomeTree(distant,tree,height);
            }

            Color stone = IsSnow ? Pigment(.57f,.55f,.55f) : Pigment(.59f,.54f,.45f);
            Color groundPlant = IsSnow ? Pigment(.66f,.56f,.37f) : Pigment(.43f,.52f,.27f);
            for (int i=0;i<180;i++)
            {
                float z = Range(random,bounds.yMin+3f,bounds.yMax-3f);
                float axis = IsRiceCountry && i%4>=2 ? RiceSecondChannel(z) : CreekAxisAt(z);
                float x = i<55 && !IsOasis && bounds.Contains(new Vector2(axis,z))
                    ? axis+(i%2==0 ? -1 : 1)*((IsRiceCountry ? RiceChannelWidth(z) : BiomeCreekHalfWidth(z))+Range(random,.6f,2.25f))
                    : Range(random,bounds.xMin+3f,bounds.xMax-3f);
                var center = new Vector2(x,z);
                if (!tile.Place(center)) continue;
                float size = Range(random,.28f,.95f);
                float angle = Range(random,0f,Mathf.PI*2f);
                var position = new Vector3(x,tile.Terrain(x,z)-size*.09f,z);
                if (i%3==0)
                    AddGroundPlant(cover,random,position,groundPlant);
                else
                {
                    Color tint = stone*Range(random,.87f,1.15f);
                    shape.Ring(position,size,size*.52f,size*.74f,5,angle,tint);
                    if (IsSnow)
                        shape.Ring(position+Vector3.up*(size*.65f),size*.58f,size*.46f,size*.13f,5,angle,Pigment(.93f,.89f,.89f));
                    if (size>=.62f)
                        distant.Ring(position,size,size*.52f,size*.74f,4,angle,IsSnow ? Color.Lerp(tint,Pigment(.91f,.88f,.87f),.44f) : tint);
                }
                for (int piece=0;piece<4;piece++)
                {
                    Vector2 point = center+new Vector2(Range(random,-1.5f,1.5f),Range(random,-1.5f,1.5f));
                    if (tile.Place(point))
                        pebbles.Add(new BakedPebble(point-tile.bounds.center,Range(random,.08f,.20f),angle+piece,.11f,.8f));
                }
            }
        }

        private static void MakeExtensionSplats(ExtensionTile tile,List<TreePlacement> trees,List<BakedPebble> pebbles,
            out Texture2D weights,out Texture2D dressing)
        {
            const int size = 256;
            var colors = new Color32[size*size];
            var details = new Color32[colors.Length];
            for (int z=0;z<size;z++)
                for (int x=0;x<size;x++)
                {
                    float u = tile.bounds.xMin+(x+.5f)*MapSize/size;
                    float v = tile.bounds.yMin+(z+.5f)*MapDepth/size;
                    Vector2 near = WorldOriginEdges.Nearest(u,v);
                    float fade = Curve(.3f,5f,Vector2.Distance(near,new Vector2(u,v)));
                    Color paint = tile.Paint(u,v);
                    if (fade<1f) paint = Color.Lerp(tile.seam.Weights(near),paint,fade);
                    colors[z*size+x] = paint;
                    if (fade<1f) details[z*size+x] = Color.Lerp(tile.seam.Details(near),Color.clear,fade);
                }
            foreach (TreePlacement tree in trees)
            {
                var point = tree.Point-tile.bounds.center;
                var cast = point-new Vector2(SunDirection.x,SunDirection.z)*(tree.Height*.63f/SunDirection.y);
                StampShadow(colors,size,cast,tree.Height*.35f,tree.Height*.44f,IsSnow ? .25f : .29f,true);
                StampShadow(colors,size,point,tree.Height*.23f,tree.Height*.19f,.38f,false);
            }
            BakePebbles(pebbles,details,size);
            weights = ExtensionTexture("Weights",colors,size);
            dressing = ExtensionTexture("Dressing",details,size);
        }

        private static Texture2D ExtensionTexture(string name,Color32[] pixels,int size)
        {
            var texture = new Texture2D(size,size,TextureFormat.RGBA32,false,true)
            {
                name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }
    }
}
