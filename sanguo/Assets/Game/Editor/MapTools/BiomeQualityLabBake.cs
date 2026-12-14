using System;
using System.IO;
using System.Linq;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const string LabScene = "Assets/Game/Scenes/Benchmarks/BiomeQualityLab.unity";
        private const string LabRoot = "Assets/Game/Content/Shared/TerrainLook";
        private const string LabSource = "../../asset-sources/Terrain/FourBiomesWorld/QualityLab/Canopy.png";
        private static readonly RectInt[] GroundCoverCells =
        {
            new(9,969,304,237), new(322,971,296,236), new(633,954,297,274), new(946,984,303,215)
        };

        private static Texture2D PackGroundCover()
        {
            var source = new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            if (!source.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath,LabSource))) ||
                source.width != 1254 || source.height != 1254)
                throw new InvalidDataException("Unexpected canopy sheet size.");
            const int cell = 256, pad = 6;
            var tex = new Texture2D(1024,256,TextureFormat.RGBA32,true,false) { name="Ground cover", wrapMode=TextureWrapMode.Clamp };
            var pixels = new Color32[1024*256];
            for (int k = 0; k < GroundCoverCells.Length; k++)
            {
                RectInt r = GroundCoverCells[k];
                for (int y = 0; y < cell-pad*2; y++)
                for (int x = 0; x < cell-pad*2; x++)
                {
                    float sx = r.x + (x+.5f)/(cell-pad*2)*r.width;
                    float sy = r.yMax - (y+.5f)/(cell-pad*2)*r.height;
                    Color c = source.GetPixelBilinear(sx/source.width,1f-sy/source.height);
                    if (c.a < .20f) continue;
                    pixels[k*cell+pad+x+(pad+y)*1024] = c;
                }
            }
            UnityEngine.Object.DestroyImmediate(source);
            tex.SetPixels32(pixels);
            tex.Apply(true,true);
            return tex;
        }

        [MenuItem("Sanguo/Map Workshop/Bake Terrain Quality Lab")]
        public static void BakeQualityLab()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            var camera = new GameObject("TerrainLab",typeof(Camera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.transform.rotation = Quaternion.Euler(45,0,0);
            camera.backgroundColor = new Color(.25f,.25f,.2f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.allowHDR = camera.allowMSAA = false;
            var lab = camera.gameObject.AddComponent<BiomeQualityLab>();
            lab.samples = new BiomeQualityLab.Sample[4];
            // Keep the original path and GUID. Only the four ground cover cells ship now.
            var atlas = PersistWorldAsset(PackGroundCover(),LabRoot+"/Canopy.asset");
            var brush = PersistWorldAsset(BakeGravelBrush(),LabRoot+"/SurfaceDetail.asset");
            var trees = PersistWorldAsset(new Material(Shader.Find("Sanguo/TerrainLab/Trees")),LabRoot+"/Trees.mat");
            var foliage = new Material(Shader.Find("Sanguo/TerrainLab/Cutout"));
            foliage.SetTexture("_Atlas",atlas);
            foliage = PersistWorldAsset(foliage,LabRoot+"/Foliage.mat");
            var stone = PersistWorldAsset(new Material(Shader.Find("Sanguo/TerrainLab/Stone")),LabRoot+"/Stone.mat");
            var regions = new[] { Bamboo,RiceCountry,SnowPass,RedOasis };
            var keys = new[] { "1-3","1-8","5-8","5-2" };
            var foci = new[] { new Vector2(-19,5),new Vector2(-16,8),new Vector2(-29,8),new Vector2(-22,0) };
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    activeSample = regions[i];
                    string file = "Assets/Game/Content/Biomes/FourBiomesWorld/tile-"+keys[i]+"/Tile.prefab";
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(file));
                    go.name = "Original "+activeSample.Id;
                    foreach (string id in new[] { "Gatehouse","Pass landmarks and troop groups" })
                    {
                        Transform landmark = go.transform.Find(id);
                        if (landmark) landmark.gameObject.SetActive(false);
                    }
                    var ground = go.transform.Find(IsOasis ? "Grassland, ridge and creek" : "Terrain");
                    Mesh terrain = ground.GetComponent<MeshFilter>().sharedMesh;
                    var look = new LookBake(terrain);
                    lab.samples[i] = look.Export(go,terrain,stone,foliage,trees,brush,foci[i]);
                    go.SetActive(false);
                    lab.samples[i].revised.SetActive(i == 0);
                }
            }
            finally { activeSample = null; }
            var start = lab.samples[0].center+lab.samples[0].focus;
            camera.orthographicSize = lab.look.zoom;
            camera.transform.position = new Vector3(start.x,111,start.y-110);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene,LabScene)) throw new IOException(LabScene);
        }

        public static void BuildQualityLab()
        {
            string target = Environment.GetEnvironmentVariable("SANGUO_TERRAIN_LAB");
            if (string.IsNullOrWhiteSpace(target) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
                throw new IOException("SANGUO_TERRAIN_LAB must specify a new, empty build folder.");
            BakeQualityLab();
            BuildWebScene(target,LabScene,fastStart:true);
            string page = Path.GetFullPath(Path.Combine(Application.dataPath,"../../tools/web/terrain-look"));
            string loader = Directory.GetFiles(Path.Combine(target,"Build"),"*.loader.js").Single();
            string prefix = Path.GetFileName(loader).Replace(".loader.js","");
            File.WriteAllText(Path.Combine(target,"index.html"),File.ReadAllText(Path.Combine(page,"index.html")).Replace("__BUILD__",prefix));
            foreach (string file in new[] { "lab.js","lab.css" }) File.Copy(Path.Combine(page,file),Path.Combine(target,file));
        }

        private sealed partial class LookBake
        {
            private const int W = 384, H = 512;
            private readonly float[] heights = new float[W*H];
            private readonly Color[] occlusion = new Color[W*H];
            private readonly Texture2D control;
            private readonly Batch[] layers = Enumerable.Range(0,12).Select(_=>new Batch()).ToArray();
            private readonly float origin = IsOasis ? 0f : 192f;
            private readonly System.Random rng = new System.Random(689);
            private float R(float lo,float hi) => Range(rng,lo,hi);
            private float U(float x) => (x-centerX) / MapSize + .5f;
            private float V(float z) => (z-origin) / MapDepth + .5f;
            private int Ix(float x) => Mathf.Clamp((int)(U(x)*W),0,W-1);
            private int Iz(float z) => Mathf.Clamp((int)(V(z)*H),0,H-1);
            private float X(int i) => ((i+.5f)/W-.5f)*MapSize+centerX;
            private float Z(int j) => ((j+.5f)/H-.5f)*MapDepth+origin;
            private float Y(float x,float z) => heights[Iz(z)*W+Ix(x)];
            private static Color Palette(string hex)
            {
                ColorUtility.TryParseHtmlString("#"+hex,out Color c);
                return c;
            }

            public LookBake(Mesh terrain, CombinedTile tile = null, CombinedLandscape combined = null)
            {
                world = combined;
                if (tile == null)
                    control = AssetDatabase.LoadAssetAtPath<Texture2D>(SampleAssets+
                        (IsOasis ? "/GroundWeights.asset" : "/World/tile-1-3/Weights.asset"));
                else
                {
                    worldOffset = tile.offset;
                    centerX = tile.bounds.center.x - worldOffset.x;
                    origin = tile.bounds.center.y - worldOffset.y;
                    control = tile.control;
                    rng = new System.Random(689 + (int)centerX * 397 + (int)origin * 17);
                }
                // Sample the exact source triangles, including the adaptive grid and the river bed.
                Vector3[] points = terrain.vertices;
                int[] ids = terrain.triangles;
                for (int t = 0; t < ids.Length; t += 3)
                {
                    Vector3 a = points[ids[t]], b = points[ids[t+1]], c = points[ids[t+2]];
                    Vector3 u = b-a, v = c-a;
                    float det = u.x*v.z-v.x*u.z;
                    if (Mathf.Abs(det)<1e-6f) continue;
                    int xmax = Ix(Mathf.Max(a.x,Mathf.Max(b.x,c.x)));
                    int zmax = Iz(Mathf.Max(a.z,Mathf.Max(b.z,c.z)));
                    for (int j = Iz(Mathf.Min(a.z,Mathf.Min(b.z,c.z))); j <= zmax; j++)
                    for (int i = Ix(Mathf.Min(a.x,Mathf.Min(b.x,c.x))); i <= xmax; i++)
                    {
                        float dx = X(i)-a.x, dz = Z(j)-a.z;
                        float l = (dx*v.z-dz*v.x)/det, m = (u.x*dz-u.z*dx)/det;
                        if (l>=-.0001f && m>=-.0001f && l+m<=1.0001f)
                            heights[j*W+i] = a.y+l*u.y+m*v.y;
                    }
                }
            }

            private Texture2D BakeLand(int study = 0)
            {
                Color dry = Palette(IsSnow?"eee3e0":IsOasis?"dfaa6e":IsRiceCountry?"c5aa68":"ceaa65");
                Color plant = Palette(IsSnow?"ccc7d1":IsOasis?"b58f54":IsRiceCountry?"93924e":"869044");
                Color track = Palette(IsSnow?"dcc5b2":IsOasis?"f3c48b":"e6bd80");
                Color water = Palette(IsSnow?"688599":IsOasis?"38867a":IsRiceCountry?"518977":"498076");
                Color side = Palette(IsSnow?"76686a":IsOasis?"ac6844":"88714e");
                var fields = world?.NoiseMaps;
                var color = new Color32[W*H];
                for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int at = j*W+i;
                    float x = world == null ? X(i) : centerX + (i/(W-1f)-.5f)*MapSize;
                    float z = world == null ? Z(j) : origin + (j/(H-1f)-.5f)*MapDepth;
                    Vector2 point = new Vector2(x,z)+worldOffset;
                    float fade = 1f;
                    Vector4 weights = default;
                    if (world != null)
                    {
                        weights = CombinedLandscape.Mix(point);
                        dry = WorldColor(0,weights);
                        plant = WorldColor(1,weights);
                        track = WorldColor(2,weights);
                        water = WorldColor(3,weights);
                        side = WorldColor(4,weights);
                        fade = Mathf.Clamp01(Mathf.Min(Mathf.Min(i,W-1-i),Mathf.Min(j,H-1-j))*.16f);
                    }
                    Color mask = ControlAt(x,z);
                    float edge = ShoreAt(x,z);
                    float localX = x, localZ = z;
                    x = point.x;
                    z = point.y;
                    float broad = Noise(x*.096f,z*.096f) - .5f;
                    float dab = Noise(x*.80f-z*.3f,z*1.8f+x*.54f)-.5f;
                    float stipple = Noise(x*2.32f,z*2.21f)-.5f;
                    float wet = 1-Curve(.15f,4f,edge);
                    float forest = Mathf.Max(occlusion[at].r,occlusion[at].g)*fade;
                    float green = mask.r*.49f + broad*.42f + dab*.22f + stipple*.12f + wet*.35f + forest*.45f;
                    Color baseTone = Color.Lerp(dry,plant,Curve(-.11f,.76f,green));
                    // Keep the old river, wet bank and packed road core intact.
                    float paint = fields == null ? 0f : Curve(.3f,2f,edge) * (1-Curve(.15f,.55f,mask.g));
                    float snowCover = 0f;
                    if (paint > 0f)
                    {
                        Color surface = fields.Ground(point, weights, green, out float frost);
                        if ((study & 3) != 0) surface = fields.Study(point,weights,green,frost,study);
                        if ((study & 4) != 0) surface *= 1 + GroundNoise.Brush(point,weights,frost,forest,heights[at]*fade);
                        baseTone = Color.Lerp(baseTone, surface, paint);
                        snowCover = frost * paint;
                        // The main map uses two tree layers. The lab keeps B for its third layer.
                        occlusion[at].b = snowCover;
                    }
                    if (footprints == null || study != 7)
                    {
                        float road = Curve(.04f,.79f,mask.g+(dab*.34f+broad*.42f)*Mathf.Min(1,mask.g*6));
                        baseTone = Color.Lerp(baseTone,track*(1f-.088f*Curve(.71f,.91f,mask.g)),road);
                    }
                    else if (mask.g>.005f)
                    {
                        // Follow the continuous control field even at forks. Smooth the
                        // shoulder, then interrupt the worn wheel lines independently.
                        float g=mask.g+(.12f*dab+.09f*broad)*Mathf.Min(1,mask.g*5);
                        float verge=Curve(.01f,.52f,g);
                        float packed=Curve(.18f,.71f,g);
                        float groove=1-Curve(.035f,.155f,Mathf.Abs(g-.69f));
                        float wear=Curve(.29f,.67f,Noise(x*.32f,z*.33f)+dab*.21f);
                        float center=Curve(.8f,.98f,g);
                        Color dust=track*(1+.027f*weights.y-.082f*weights.w);
                        baseTone=Color.Lerp(baseTone,dust*.81f,.56f*verge);
                        baseTone=Color.Lerp(baseTone,dust*(1-.14f*groove*wear-.025f*center+.045f*broad),packed);
                    }
                    float slope = Mathf.Max(Mathf.Abs(Y(localX-.5f,localZ)-Y(localX+.5f,localZ)),
                        Mathf.Abs(Y(localX,localZ+.5f)-Y(localX,localZ-.5f)))*fade;
                    float rock = Curve(.58f,1.55f,slope+dab*.4f+mask.b*.16f)*(1-wet);
                    if (paint > 0f && rock > 0f) side *= 1 + .16f * fields.RockTone(point) * paint;
                    baseTone = Color.Lerp(baseTone,side,rock*.92f);
                    float tint = 1 + broad*.067f + dab*.075f + stipple*.038f;
                    if (snowCover > 0f) tint = Mathf.Lerp(tint, 1 + broad*.067f, .78f * snowCover);
                    if ((study & 2) != 0)
                        tint = Mathf.Lerp(tint,1 + broad*.022f + dab*.015f + stipple*.009f,paint*(1-rock));
                    baseTone *= tint;
                    baseTone *= 1-.16f*Curve(.3f,2.6f,Y(localX+1.3f,localZ+1.4f)-heights[at])*fade;
                    float bank = edge+dab*.28f+stipple*.14f;
                    float inside = 1-Curve(-.2f,.06f,bank);
                    baseTone *= 1-.34f*(1-Curve(0,.68f,bank));
                    float riffle = Curve(.66f,.85f,Noise(x*2.9f+z*.8f,z*.98f)+broad*.24f);
                    Color river = water*(1+.16f*broad+.056f*dab+.23f*Curve(-1.35f,-.4f,bank)-.28f*Curve(-.46f,-.04f,bank));
                    river = Color.Lerp(river,PaletteFoam,riffle*.31f*Curve(-1.8f,-.3f,bank));
                    Color mixed = Color.Lerp(baseTone,river,inside);
                    if (footprints!=null && study==7)
                        mixed *= 1-.26f*DeckShade(point);
                    // Disjoint ranges around neutral 0.5 keep filtered bank pixels continuous.
                    float shoulder = Curve(.03f,.3f,mask.g)*(1-Curve(.34f,.72f,mask.g));
                    float patches = Curve(.42f,.69f,Noise(x*.21f,z*.22f)+dab*.21f);
                    float gravel = Mathf.Clamp01(.18f*patches + shoulder*.6f + occlusion[at].a*1.8f
                        + wet*.38f + gravelSites[at]);
                    gravel *= (1-Curve(.43f,.72f,mask.g)) * Curve(.17f,.61f,edge)
                        * (1-Curve(.42f,1.23f,slope)) * (IsSnow ? .56f : 1) * fade;
                    mixed.a = .5f+.5f*(inside-gravel);
                    color[at] = mixed;
                }
                var tex = new Texture2D(W,H,TextureFormat.RGBA32,true,false) { wrapMode=TextureWrapMode.Clamp };
                tex.SetPixels32(color);
                tex.Apply(true,true);
                return tex;
            }

            private static readonly Color PaletteFoam = Palette("d6e8db");

            private Texture2D BakeShade()
            {
                var texture = new Texture2D(W/2,H/2,TextureFormat.RGBA32,true,true) { wrapMode=TextureWrapMode.Clamp };
                var pixels = new Color32[W*H/4];
                for (int j = 0; j < H; j+=2)
                for (int i = 0; i < W; i+=2)
                {
                    int n = j*W+i;
                    Color shade = (occlusion[n]+occlusion[n+1]+occlusion[n+W]+occlusion[n+W+1])*.25f;
                    if (world != null && (i == 0 || j == 0 || i == W-2 || j == H-2))
                    {
                        // At a shared edge, average coverage along the edge only.
                        int p = n + (i == W-2 ? 1 : 0) + (j == H-2 ? W : 0);
                        int dx = i == 0 || i == W-2 ? 0 : 1;
                        int dz = j == 0 || j == H-2 ? 0 : W;
                        shade.b = (occlusion[p].b + occlusion[p+dx].b + occlusion[p+dz].b + occlusion[p+dx+dz].b) * .25f;
                    }
                    pixels[j/2*(W/2)+i/2] = shade;
                }
                texture.SetPixels32(pixels);
                texture.Apply(true,true);
                return texture;
            }

            public BiomeQualityLab.Sample Export(GameObject original,Mesh terrain,Material stone,Material foliage,
                Material trees,Texture2D brush,Vector2 focus)
            {
                string folder = EnsureWorldFolder(LabRoot,activeSample.Id);
                var display = new GameObject("Study "+activeSample.Id);
                display.transform.position = original.transform.position;
                var sample = new BiomeQualityLab.Sample
                {
                    original = original.GetComponent<BiomeTileLod>(), revised = display, focus = focus,
                    center = new Vector2(original.transform.position.x,original.transform.position.z+origin),
                    layers = new Renderer[12]
                };
                MakeCliffs();
                MakeRiver();
                MakeVegetation();
                var shade = BakeShade();
                var paint = new Material(Shader.Find("Sanguo/TerrainLab/Baked"));
                paint.SetTexture("_Map",PersistWorldAsset(BakeLand(),folder+"/Land.asset"));
                paint.SetTexture("_Shade",PersistWorldAsset(shade,folder+"/Occlusion.asset"));
                paint.SetTexture("_Brush",brush);
                paint.SetColor("_GravelColor", Palette(IsSnow?"948d8a":IsOasis?"b8794a":"9f8a70"));
                var obj = new GameObject("Land",typeof(MeshFilter),typeof(MeshRenderer));
                obj.transform.SetParent(display.transform,false);
                obj.GetComponent<MeshFilter>().sharedMesh = terrain;
                sample.ground = obj.GetComponent<MeshRenderer>();
                sample.ground.sharedMaterial = PersistWorldAsset(paint,folder+"/Land.mat");
                sample.ground.shadowCastingMode = ShadowCastingMode.Off;
                string[] groups = { "Crags","Canopy","Bank","Grass" };
                for (int i = 0; i < layers.Length; i++)
                {
                    string name = groups[i/3]+(i%3+1);
                    var mesh = layers[i].Build(name);
                    Material material = i>=8 ? foliage : i>=3 && i<6 ? trees : stone;
                    sample.layers[i] = AddWorldMesh(display.transform,mesh,material,folder);
                    if (i>=3 && i<6)
                    {
                        for (int strip = 0; strip < ExtraStrips; strip++)
                        {
                            Batch batch = treeStrips[i-3, strip];
                            if (batch == null) continue;
                            var column = batch.Build(name + "-" + (strip + 1));
                            AddWorldMesh(sample.layers[i].transform, column, trees, folder);
                        }
                        sample.layers[i].gameObject.SetActive(i%3<2);
                    }
                    else sample.layers[i].enabled = i%3<2;
                }
                return sample;
            }
        }
    }
}
