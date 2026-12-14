using System.Collections.Generic;
using System.IO;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed partial class LookBake
        {
            private readonly float centerX;
            private readonly Vector2 worldOffset;
            private readonly CombinedLandscape world;
            private readonly Batch distantTrees = new Batch();
            private readonly List<Vector3> treeRoots = new();
            private readonly CanopyView canopy = new();

            // Columns follow CombinedLandscape.Mix: creek, oasis, rice, snow.
            private static readonly Color[,] WorldColors =
            {
                { Palette("ceaa65"), Palette("dfaa6e"), Palette("c5aa68"), Palette("eee3e0") },
                { Palette("869044"), Palette("b58f54"), Palette("93924e"), Palette("ccc7d1") },
                { Palette("e6bd80"), Palette("f3c48b"), Palette("e6bd80"), Palette("dcc5b2") },
                { Palette("498076"), Palette("38867a"), Palette("518977"), Palette("688599") },
                { Palette("88714e"), Palette("ac6844"), Palette("88714e"), Palette("76686a") }
            };

            public static Color WorldColor(int row, Vector4 w) =>
                WorldColors[row,0]*w.x + WorldColors[row,1]*w.y +
                WorldColors[row,2]*w.z + WorldColors[row,3]*w.w;

            private Color ControlAt(float x,float z)
            {
                if (world==null) return control.GetPixelBilinear(U(x),V(z));
                Vector2 p=new Vector2(x,z)+worldOffset;
                Color controlColor=world.SurfaceControl(p);
                // Blend incoming centre lines, not their phases: interpolating
                // phases across 960 units drew loops over both original tails.
                float delta=p.y-WorldBounds.yMax;
                if (Mathf.Abs(delta)>=76) return controlColor;
                float local=p.x-(p.x>=WorldBounds.xMax ? WorldBounds.width : 0);
                float axis, amplitude, frequency;
                if (Mathf.Abs(local-132)<14) (axis,amplitude,frequency)=(132,9,.019f);
                else if (Mathf.Abs(local-262)<15) (axis,amplitude,frequency)=(262,10,.015f);
                else if (Mathf.Abs(local+130)<15) (axis,amplitude,frequency)=(-130,-10,.018f);
                else return controlColor;
                float south=Mathf.Sin(p.y*frequency);
                float north=Mathf.Sin((p.y-WorldBounds.height)*frequency);
                float center=axis+amplitude*Mathf.Lerp(south,north,Curve(-36,36,delta));
                float d=Mathf.Abs(local-center);
                float width=2.52f+.32f*(Noise(p.x*.26f,p.y*.15f)-.5f);
                float road=.90f*(1-Curve(1.08f,width,d));
                controlColor.g=Mathf.Lerp(road,controlColor.g,Curve(63,76,Mathf.Abs(delta)));
                return controlColor;
            }

            private float ShoreAt(float x, float z) => world == null ?
                BiomeShore(x, z) : world.Shore(new Vector2(x, z) + worldOffset);

            // XZ in crown radii, Y in tree heights. The rear pair forms the upper
            // shoulders in the 45-degree map view. Keep the apex and ground anchor.
            private static readonly Vector3[] CreekRing =
            {
                new(1.17f, .56f, 0), new(.70f, .68f, .79f), new(-.70f, .68f, .79f),
                new(-1.17f, .56f, 0), new(-.64f, .44f, -.82f), new(.64f, .44f, -.82f)
            };

            private static Vector3 CreekCrownPoint(Vector3 root, float height, float radius, int index, float lean)
            {
                Vector3 p = CreekRing[index];
                return root + new Vector3(radius * (p.x + .14f * lean * p.z),
                    height * (p.y + .04f * lean * p.x), radius * p.z);
            }

            // Only the pre-landscape creek repair tool still accepts the octet layout.
            private void LegacyCreekTree(Vector3 root, Vector3 up, float r, Color leaf, Tree species)
            {
                bool pointed = IsSnow || species == Tree.Larch || species == Tree.Spruce || species == Tree.Poplar;
                Vector3 crown = root + up * (pointed ? .25f : .44f);
                int first = distantTrees.Count;
                if (species == Tree.Poplar) r *= .6f;
                // Do not advance the placement sequence when varying silhouettes.
                bool creek = activeSample == Bamboo;
                float lean = creek ? Mathf.Sin(root.x + 1.7f * root.z) : 0;
                for (int i = 0; i < 6; i++)
                {
                    Vector3 point = crown + Radial(i * Mathf.PI / 3) * r;
                    originalRings?.Add(point);
                    if (creek) point = CreekCrownPoint(root, up.y, r, i, lean);
                    else if (species==Tree.Willow)
                        point=root+Radial(i*Mathf.PI/3)*r*1.19f+up*(i%2==0 ? .25f : .47f);
                    else if (!pointed && species!=Tree.Scrub)
                        point=CreekCrownPoint(root,up.y,r,i,Mathf.Sin(root.x+1.7f*root.z));
                    distantTrees.Point(point, leaf * .71f);
                }
                int top = distantTrees.Point(root + up, IsSnow ? Palette("f3ebe4").linear : leaf * 1.32f);
                int foot = distantTrees.Point(root, leaf * .49f);
                for (int i = 0; i < 6; i++)
                {
                    int a = first + i, b = first + (i + 1) % 6;
                    distantTrees.Triangle(a,b,top);
                    distantTrees.Triangle(b,a,foot);
                }
            }

            // Trace the same signed shore as placement and navigation. Neighboring cells
            // share intersection points, even on split channels and tile boundaries.
            private void WorldBanks()
            {
                var edge = new Vector2[4];
                for (int j = 0; j < MapDepth; j++)
                for (int i = 0; i < MapSize; i++)
                {
                    float x = centerX - MapSize * .5f + i, z = origin - MapDepth * .5f + j;
                    float a = ShoreAt(x,z), b = ShoreAt(x+1,z), c = ShoreAt(x+1,z+1), d = ShoreAt(x,z+1);
                    int found = 0;
                    if ((a<0)!=(b<0)) edge[found++] = new Vector2(x+a/(a-b),z);
                    if ((b<0)!=(c<0)) edge[found++] = new Vector2(x+1,z+b/(b-c));
                    if ((d<0)!=(c<0)) edge[found++] = new Vector2(x+d/(d-c),z+1);
                    if ((a<0)!=(d<0)) edge[found++] = new Vector2(x,z+a/(a-d));
                    for (int k = 0; k < found; k+=2) BankSpan(edge[k],edge[k+1]);
                }
            }

            private Vector2 Inland(Vector2 p)
            {
                float x = p.x, z = p.y;
                return new Vector2(ShoreAt(x+.21f,z)-ShoreAt(x-.21f,z),
                    ShoreAt(x,z+.21f)-ShoreAt(x,z-.21f)).normalized;
            }

            private void BankSpan(Vector2 a, Vector2 b)
            {
                var p = (a+b)*.5f;
                var w = CombinedLandscape.Mix(p+worldOffset);
                Color soil = WorldColor(4,w).linear, rim = WorldColor(1,w).linear;
                Vector3 Lip(Vector2 q)
                {
                    float h = Y(q.x,q.y) + .25f - .11f*w.z + .16f*Noise(q.x*1.2f,q.y*.76f);
                    return new Vector3(q.x,h,q.y);
                }
                Vector3 Back(Vector2 q)
                {
                    q += Inland(q)*.93f;
                    return new Vector3(q.x,Y(q.x,q.y)-.12f,q.y);
                }
                var u = Lip(a);
                var v = Lip(b);
                layers[6].Quad(u-Vector3.up,v-Vector3.up,v,u,soil*.4f,soil*R(.76f,1.21f));
                layers[6].Quad(u,v,Back(b),Back(a),rim*.97f,rim);
                Vector2 land = p+Inland(p)*1.1f;
                float length = (a-b).magnitude;
                if (Reserved(land+worldOffset,1.15f)) return;
                Vector2 wp=p+worldOffset;
                float group=Curve(.40f,.67f,Noise(wp.x/14,wp.y/10));
                if (R(0,1)<(.025f+.42f*group)*length)
                {
                    Stone(7,p.x,p.y,R(.42f,.93f)*(1-.27f*w.z));
                    GravelPatch(land.x,land.y,1.6f);
                    if (IsSnow && R(0,1)<.42f)
                    {
                        Vector2 ice = p+(p-land)*.92f;
                        float y = Y(ice.x,ice.y);
                        Boulder(7,ice.x,ice.y,.58f,.39f,y-.21f,y+.11f,0,soil,WorldColor(0,w).linear);
                    }
                }
                if (R(0,1)<(.035f+.27f*group)*length && CanPlant(land.x,land.y,.36f))
                {
                    float h = R(.92f,1.81f);
                    Plant(8,IsSnow ? 3 : IsRiceCountry || IsOasis ? 2 : 0,land.x,land.y,h,h*1.15f);
                }
            }

            private void BuildWorldGeometry()
            {
                PrepareFootprints();
                MakeCliffs();
                WorldBanks();
                MakeVegetation();
            }

            public (Texture2D land, Texture2D shade) BakeSurfaceMaps()
            {
                BuildWorldGeometry();
                var land=BakeLand(7);
                WallContact();
                return (land, BakeShade());
            }

            public string ExportWorld(GameObject source, MeshFilter ground, string folder)
            {
                GameObject root=BuildLandscape(source,ground,folder);
                string path = folder+"/Landscape.prefab";
                if (!PrefabUtility.SaveAsPrefabAsset(root,path)) throw new IOException(path);
                Object.DestroyImmediate(root);
                return path;
            }

            public GameObject BuildLandscape(GameObject source, MeshFilter ground, string folder)
            {
                // Null folder selects a transient PlayMode comparison.
                var maps = BakeSurfaceMaps();
                var root = new GameObject("Landscape");
                root.transform.position = source.transform.position;
                var paint = new Material(Shader.Find("Sanguo/TerrainLab/Baked"));
                paint.SetTexture("_Map",folder==null ? maps.land : PersistWorldAsset(maps.land,folder+"/Land.asset"));
                paint.SetTexture("_Shade",folder==null ? maps.shade : PersistWorldAsset(maps.shade,folder+"/Shade.asset"));
                paint.SetTexture("_Brush",AssetDatabase.LoadAssetAtPath<Texture2D>(LabRoot+"/SurfaceDetail.asset"));
                paint.SetColor("_GravelColor",Palette(IsSnow?"948d8a":IsOasis?"b8794a":"9f8a70"));
                paint.SetVector("_WorldTile",new Vector4(1-1f/W,1-1f/H,.5f/W,.5f/H));
                paint.SetVector("_Finish",new Vector4(0,.80f,.75f,0));
                paint.SetVector("_Canopy",new Vector4(1,1,0,1));
                var surface = new GameObject(ground.name,typeof(MeshFilter),typeof(MeshRenderer));
                surface.transform.SetParent(root.transform,false);
                surface.GetComponent<MeshFilter>().sharedMesh = ground.sharedMesh;
                var renderer = surface.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = folder==null ? paint : PersistWorldAsset(paint,folder+"/Land.mat");
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                foreach (string label in new[] { "Gatehouse", "Pass landmarks and troop groups" })
                {
                    Transform original = source.transform.Find(label);
                    if (!original) continue;
                    Transform clone = Object.Instantiate(original,root.transform,false);
                    clone.name = label;
                }

                var stone = AssetDatabase.LoadAssetAtPath<Material>(LabRoot+"/Stone.mat");
                var trees = AssetDatabase.LoadAssetAtPath<Material>(LabRoot+"/Trees.mat");
                var foliage = AssetDatabase.LoadAssetAtPath<Material>(LabRoot+"/Foliage.mat");
                var near = new List<Renderer>();
                var details = new List<Renderer>();
                Renderer Add(Batch batch, string name, Material material)
                {
                    var mesh = batch.Build(name);
                    mesh.UploadMeshData(true);
                    return AddWorldMesh(root.transform,mesh,material,folder);
                }
                void Section(Batch left, Batch right, int id)
                {
                    if (left == null && right == null) return;
                    var batch = left ?? right;
                    if (left != null && right != null) batch.Append(right);
                    if (batch.Count > 0) near.Add(Add(batch,"Grove"+id,trees));
                }
                Section(layers[3],layers[4],0);
                for (int i = 0; i < ExtraStrips; i++)
                    Section(treeStrips[0,i],treeStrips[1,i],i+1);
                var cliffs = layers[0];
                cliffs.Append(layers[6]);
                // Keep shoreline stones and their contact at both zoom levels.
                cliffs.Append(layers[7]);
                if (cliffs.Count > 0) Add(cliffs,"RockAndBank",stone);
                var extra = new Batch();
                if (!IsSnow && !IsRiceCountry) extra.Append(layers[1]);
                extra.Append(layers[2]);
                if (extra.Count > 0) near.Add(Add(extra,"RaisedRocks",stone));
                var grass = layers[9];
                if (IsSnow || IsRiceCountry) grass.Append(layers[10]);
                var shore = layers[8];
                CheckPlanting(grass,shore,folder);
                if (shore.Count > 0) near.Add(Add(shore,"ShoreCover",foliage));
                if (grass.Count > 0) details.Add(Add(grass,"GroundCover",foliage));
                var far = distantTrees.Count == 0 ? null : Add(distantTrees,"TreeSilhouettes",trees);
                var lod = root.AddComponent<BiomeTileLod>();
                lod.Configure(near.Count == 0 ? null : near[0],far,details.ToArray());
                if (near.Count != 0) near.RemoveAt(0);
                lod.SetNearSections(near.ToArray());
                return root;
            }
        }
    }
}
