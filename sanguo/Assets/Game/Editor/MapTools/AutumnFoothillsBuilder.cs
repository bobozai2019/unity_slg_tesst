using System;
using System.Collections.Generic;
using System.IO;
using Sanguo.Presentation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const string Assets = "Assets/Game/Content/Biomes/AutumnFoothills";
        private const string ScenePath = "Assets/Game/Scenes/AutumnFoothills.unity";
        private const float MapSize = 132f;
        private const float MapDepth = 192f;
        private const int AdaptiveCoarseSteps = 96;

        [MenuItem("Sanguo/Map Workshop/Create Autumn Foothills Sample")]
        public static void Build()
            => BuildSample(null);

        private static void BuildSample(BiomeSample sample)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            activeSample=sample;
            try { GenerateSample(); }
            finally { activeSample=null; }
        }

        private static void GenerateSample()
        {
            string assets=SampleAssets;
            if (activeSample!=null && !AssetDatabase.IsValidFolder(assets))
                AssetDatabase.CreateFolder("Assets/Game/Content/Biomes",activeSample.Id);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            var shader = Shader.Find("Sanguo/AutumnFoothills/Ground");
            if (!shader || !shader.isSupported)
                throw new InvalidOperationException("Autumn ground shader unavailable.");

            var trees = activeSample==null ? PlanTrees() : PlanBiomeTrees();
            var grass = PlanGrass();
            var bakedPebbles = new List<BakedPebble>();
            var grove = activeSample==null ? MakeScenery(trees,bakedPebbles) : MakeBiomeScenery(trees,bakedPebbles);
            var gatehouse = MakeGatehouse();
            var exposedRock = activeSample==null ? MakeEscarpmentRocks() : MakeBiomeEscarpment();
            var landmarks = activeSample==null ? null : MakeBiomeLandmarks();
            var dressing = PlanGroundDressing(trees);
            var lowCover = MakeLowCover(dressing,bakedPebbles);
            var meadow = MakeGrass(grass,bakedPebbles);
            var control = MakeWeights(trees,grass,grove,gatehouse,exposedRock,lowCover,landmarks);
            SaveAsset(ResizeForBuild(control,ControlSplatSize,true),"GroundWeights.asset");
            SaveAsset(ResizeForBuild(MakeDressingMask(dressing,bakedPebbles),DressingSplatSize,false),"GroundDressing.asset");
            Debug.Log($"Autumn Foothills baked {bakedPebbles.Count} small stones into GroundDressing.");
            var ground = new Material(shader);
            ground.SetTexture("_Control", AssetDatabase.LoadAssetAtPath<Texture2D>(assets + "/GroundWeights.asset"));
            ground.SetTexture("_Dressing",AssetDatabase.LoadAssetAtPath<Texture2D>(assets + "/GroundDressing.asset"));
            ground.SetVector("_CreekAxis",CreekParameters);
            ground.SetFloat("_CreekSmallFrequency",MinorCreekFrequency);
            if (activeSample!=null) ConfigureBiomeGround(ground);
            var paintedDetail = LoadPaintedDetail();
            if (paintedDetail != null)
            {
                ground.SetTexture("_PaintedDetail",paintedDetail);
                ground.SetFloat("_PaintedStrength",activeSample==null ? .39f : IsSnow ? .19f : .29f);
            }
            AddMesh("Grassland, ridge and creek", MakeGround(), ground);
            AddMesh("Meadow details",meadow,MakeDetailMaterial(shader));
            var groveMaterial = MakeDetailMaterial(shader);
            if (activeSample!=null) groveMaterial.SetFloat("_UseVertexColor",3f);
            AddMesh("Autumn groves and rocks", grove, groveMaterial);
            AddMesh("Gatehouse", gatehouse, MakeDetailMaterial(shader));
            var rockMaterial = MakeDetailMaterial(shader);
            rockMaterial.SetFloat("_UseVertexColor",2);
            AddMesh("Exposed cliff rock",exposedRock,rockMaterial);
            AddMesh("Leaf litter and scree",lowCover,MakeDetailMaterial(shader));
            if (landmarks!=null) AddMesh("Pass landmarks and troop groups",landmarks,MakeDetailMaterial(shader));

            var camera = new GameObject("Portrait Camera", typeof(Camera), typeof(AutumnFoothillsCamera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.55f, .58f, .43f);
            camera.orthographic = true;
            camera.orthographicSize = 25f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.transform.position = new Vector3(1f, 45f, -41f);
            camera.transform.LookAt(new Vector3(1f, 1.7f, 1f));
            if (activeSample!=null)
            {
                camera.orthographicSize=IsSnow ? 27f : 31f;
                Vector3 aim=IsSnow ? new Vector3(-1f,1.1f,6f) : new Vector3(-7.5f,1.1f,.5f);
                if (IsRiceCountry || IsOasis)
                {
                    camera.orthographicSize = 35f;
                    aim = IsRiceCountry ? new Vector3(5f,1.1f,1.8f) : new Vector3(-1.2f,1.1f,3f);
                }
                camera.transform.position=aim+(IsOasis ? new Vector3(-24f,46.9f,-47f) : new Vector3(29f,46.9f,-44f));
                camera.transform.LookAt(aim);
            }
            AssetDatabase.SaveAssets();
            string scenePath=activeSample?.Scene ?? ScenePath;
            if (!EditorSceneManager.SaveScene(scene,scenePath))
                throw new IOException("Could not save " + scenePath);
        }

        public static void BuildWebPreview()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_WEB");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set SANGUO_FOOTHILLS_WEB to the WebGL output directory.");
            Build();
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE")))
                Capture();
            BuildWebScene(output,ScenePath);
        }

        private static void BuildWebScene(string output,string scenePath,bool allowPreviewHttp = false,bool fastStart = false)
        {
            var webSettings = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
            var optimization = webSettings?.GetProperty("codeOptimization");
            var previousOptimization = optimization?.GetValue(null);
            var previousCompression = PlayerSettings.WebGL.compressionFormat;
            var previousHttp = PlayerSettings.insecureHttpOption;
            var previousSplash = PlayerSettings.SplashScreen.show;
            var previousGeneration = PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.WebGL);
            try
            {
                if (optimization != null)
                    optimization.SetValue(null, Enum.Parse(optimization.PropertyType,"BuildTimes"));
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                if (allowPreviewHttp) PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
                if (fastStart)
                {
                    PlayerSettings.SplashScreen.show = false;
                    PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL,Il2CppCodeGeneration.OptimizeSize);
                }
                // The battle bootstrap is injected by a scene callback. Unity's incremental
                // scene cache cannot see the two static switches used by that callback.
                const string variantKey = "Sanguo.LastWebSceneVariant";
                string variant = $"{scenePath}|{LocalBattleTools.TestBuild}|{LocalBattleTools.MobileStress}|{GMBuild.Including}|{WorldLayerBuild.Version}";
                bool changed = SessionState.GetString(variantKey, "") != variant;
                SessionState.EraseString(variantKey);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    locationPathName = output,
                    options = changed ? BuildOptions.CleanBuildCache : BuildOptions.None,
                    extraScriptingDefines = GMBuild.Including ? new[] { "SANGUO_GM" } : Array.Empty<string>(),
                    scenes = new[] { scenePath },
                    target = BuildTarget.WebGL
                });
                if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new InvalidOperationException($"Autumn Foothills WebGL build {report.summary.result}.");
                SessionState.SetString(variantKey, variant);
            }
            finally
            {
                if (optimization != null)
                    optimization.SetValue(null,previousOptimization);
                PlayerSettings.WebGL.compressionFormat = previousCompression;
                if (allowPreviewHttp) PlayerSettings.insecureHttpOption = previousHttp;
                if (fastStart)
                {
                    PlayerSettings.SplashScreen.show = previousSplash;
                    PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL,previousGeneration);
                }
                AssetDatabase.SaveAssets();
            }
        }

        public static void Capture()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var camera = Camera.main;
            if (!scene.IsValid() || !camera)
                throw new InvalidOperationException("Sample camera missing.");

            string output = Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE");
            if (string.IsNullOrEmpty(output))
                throw new InvalidOperationException("Set SANGUO_FOOTHILLS_CAPTURE to a PNG output path.");
            CaptureFrame(camera,output);

            string detailDirectory = Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE_DETAILS");
            if (string.IsNullOrWhiteSpace(detailDirectory)) return;
            Directory.CreateDirectory(detailDirectory);
            Vector3 originalPosition = camera.transform.position;
            float originalSize = camera.orthographicSize;
            try
            {
                camera.orthographicSize = 12f;
                camera.transform.position = originalPosition+new Vector3(-4f,0,-4f);
                CaptureFrame(camera,Path.Combine(detailDirectory,"scree-close.png"));
                camera.transform.position = originalPosition+new Vector3(7f,0,14f);
                CaptureFrame(camera,Path.Combine(detailDirectory,"woodland-close.png"));
                CaptureCreekView(camera,originalPosition,Path.Combine(detailDirectory,"creek-close.png"));
            }
            finally
            {
                camera.transform.position = originalPosition;
                camera.orthographicSize = originalSize;
            }
        }

        private static void CaptureFrame(Camera camera,string output,int width=540,int height=960)
        {
            var target = RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var oldActive = RenderTexture.active;
            var image = new Texture2D(width,height,TextureFormat.RGB24,false);
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                    throw new InvalidOperationException("The active pipeline cannot capture this camera.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0,0,width,height),0,0);
                File.WriteAllBytes(output, image.EncodeToPNG());
                Debug.Log($"Foothills captured at {width} × {height}.");
            }
            finally
            {
                RenderTexture.active = oldActive;
                UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        public static void RebuildAndCapture()
        {
            Build();
            Capture();
        }

        private static void AddMesh(string name, Mesh mesh, Material material)
        {
            string stem = mesh.name;
            SaveAsset(mesh, stem + ".asset");
            SaveAsset(material, stem + ".mat");
            var view = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            view.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SampleAssets + "/" + stem + ".asset");
            var renderer = view.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SampleAssets + "/" + stem + ".mat");
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static Material MakeDetailMaterial(Shader shader)
        {
            var material = new Material(shader);
            material.SetFloat("_UseVertexColor",1);
            return material;
        }

        private static Texture2D LoadPaintedDetail()
        {
            string path = Assets + "/MeadowSurfaceInk.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;
            if (importer.sRGBTexture || !importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Repeat ||
                importer.filterMode != FilterMode.Trilinear || importer.anisoLevel != 2)
            {
                importer.sRGBTexture = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 2;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void SaveAsset(UnityEngine.Object asset, string file)
        {
            string path = SampleAssets + "/" + file;
            var previous = AssetDatabase.LoadMainAssetAtPath(path);
            if (!previous)
            {
                AssetDatabase.CreateAsset(asset, path);
                return;
            }

            if (asset is Mesh source && previous is Mesh mesh)
            {
                mesh.Clear();
                mesh.indexFormat = source.indexFormat;
                mesh.vertices = source.vertices;
                mesh.normals = source.normals;
                mesh.uv = source.uv;
                mesh.colors = source.colors;
                mesh.triangles = source.triangles;
            }
            else if (asset is Texture2D sourceTexture && previous is Texture2D texture)
            {
                if (!texture.Reinitialize(sourceTexture.width,sourceTexture.height))
                    throw new InvalidOperationException("Could not resize " + path);
                texture.SetPixels32(sourceTexture.GetPixels32());
                texture.Apply();
            }
            else
            {
                EditorUtility.CopySerialized(asset, previous);
            }
            EditorUtility.SetDirty(previous);
            UnityEngine.Object.DestroyImmediate(asset);
        }

        private static float Noise(float x, float z) => Mathf.PerlinNoise(x + 31.3f, z + 91.6f);

        private static float Curve(float from, float to, float value)
        {
            float t = Mathf.InverseLerp(from, to, value);
            return t * t * (3 - 2 * t);
        }

        private static float Ridge(float x, float z)
        {
            if (activeSample!=null) return BiomeRidge(x,z);
            float main = MainEscarpmentDistance(x,z);
            float west = HillDistance(x,z,-34f,38f,13f,18f);
            float north = HillDistance(x,z,14f,59f,13f,12f);
            float south = HillDistance(x,z,24f,-54f,12f,16f);
            return Mathf.Min(Mathf.Min(main,west),Mathf.Min(north,south));
        }

        private static float MainEscarpmentDistance(float x,float z)
        {
            float u = (x+9f+.21f*(z-6f))/10f;
            float v = (z-6f)/14f;
            float east = Mathf.Max(.91f*u+.25f*v, u-.31f*v);
            float west = Mathf.Max(-.86f*u+.40f*v,-u-.41f*v);
            float north = v-.16f*u;
            float south = -v+.27f*u;
            float distance = Mathf.Max(Mathf.Max(east,west),Mathf.Max(north,south));
            return distance+.135f*(Noise(x*.29f,z*.25f)-.5f)+.13f*(Noise(x*.15f,z*.12f)-.5f);
        }

        private static float HillDistance(float x, float z, float cx, float cz, float rx, float rz)
        {
            float u = (x-cx+.23f*(z-cz))/rx, v = (z-cz)/rz;
            return Mathf.Sqrt(u*u+v*v)+.18f*(Noise(x*.26f,z*.23f)-.5f)+.32f*(Noise(x*.14f,z*.1f)-.5f);
        }

        private const float CreekCenter = 43f;
        private const float CreekBend = 8f;
        private const float CreekFrequency = .065f;
        private const float CreekSmallBend = 2.5f;
        private const float CreekSmallFrequency = .14f;

        private static float Creek(float x,float z) => Mathf.Abs(x-CreekAxisAt(z));

        private static float RoadCenter(float z)
            => activeSample==null ? 5.2f+4.3f*Mathf.Sin((z+4f)*.078f)+2.1f*Mathf.Sin(z*.16f) : BiomeRoadCenter(z);

        private static float Trail(float z) => -8.5f + Mathf.Sin((z+8f)*.21f)*2.4f;
        private static float Ramp(float x, float z) => (1-Curve(.83f,2.65f,Mathf.Abs(x-Trail(z))))
            * Curve(-24,-16,z)*(1-Curve(1,8,z));

        private static float Height(float x, float z)
        {
            float ridge = Ridge(x, z);
            float apron = 1f - Curve(.72f, 1.38f, ridge);
            float shelf = 1f - Curve(.63f, .82f, ridge);
            if (activeSample==null) shelf = Mathf.Lerp(shelf, Curve(-15, 1, z), Ramp(x,z));
            else shelf=Mathf.Min(2.3f, BiomeShelf(x,z));
            float river = Creek(x,z);
            float creek = activeSample==null ? Curve(1.4f,3.4f,river)
                : Curve(-.37f,2.55f,BiomeShore(x,z));
            float swell = (Noise(x*.065f,z*.065f)-.45f)*.83f;
            if (IsOasis)
                swell += Mathf.Pow(.5f+.5f*Mathf.Sin(x*.21f+z*.115f+Noise(x*.048f,z*.04f)*3.5f),3f)
                    *(1-Curve(.42f,.72f,Noise(x*.024f,z*.022f)))*Curve(3f,11f,BiomeRoadDistance(x,z))*1.9f;
            float ledge = 1f-Curve(.85f, .98f, ridge);
            return (swell + apron*.85f + shelf*5.15f + ledge*.50f + .62f)*creek - .34f;
        }

        private static Color Weights(float x, float z)
        {
            float ridge = Ridge(x,z);
            float river = Creek(x,z);
            if (activeSample!=null) return BiomeWeights(x,z,ridge);
            float meadow = Noise(x*.042f,z*.046f);
            float patches = Noise(x*.24f,z*.21f)-.5f;
            float grass = Curve(.46f,.73f,meadow+patches*.24f)*.72f;
            foreach (Vector4 patch in MeadowPaint)
            {
                float dx = (x-patch.x+patches)/patch.z;
                float dz = (z-patch.y+Noise(x*.17f,z*.34f)-.5f)/patch.w;
                grass = Mathf.Max(grass, (1-Curve(.25f,1.21f,Mathf.Sqrt(dx*dx+dz*dz)))*.86f);
            }
            grass = Mathf.Max(grass, (.55f + patches*.21f)*Curve(1.8f,3.1f,river)*(1-Curve(3.3f,6.2f,river)));
            float foothill = Curve(.92f,1.17f,ridge)*(1-Curve(1.20f,1.58f,ridge));
            grass = Mathf.Max(grass,foothill*(.3f+patches*.75f));
            grass *= Mathf.Lerp(.31f,1f,Curve(.76f,1.2f,ridge));
            float distance = Mathf.Abs(x-RoadCenter(z));
            float edgeBreakup = (Noise(x*.68f,z*.71f)-.5f)*.48f;
            float roadHalfWidth = .95f + .19f*Mathf.Sin(z*.54f)+patches*.69f+edgeBreakup;
            float rut = (1-Curve(.10f,.28f,Mathf.Abs(distance-roadHalfWidth*.48f)))
                *Curve(.29f,.60f,Noise(x*.25f,z*.54f));
            float road = (1-Curve(roadHalfWidth*.37f,roadHalfWidth*1.52f,distance))*(.58f+rut*.24f);
            road = Mathf.Max(road,Ramp(x,z)*.78f);
            float rock = Curve(.58f,.69f,ridge)*(1-Curve(.88f,1.03f,ridge))*(1-Ramp(x,z));
            float bank = (1-Curve(1.8f,2.8f,river))*.45f;
            float water = (1-Curve(1.33f,1.74f,river));
            return new Color(grass*(1-bank),Mathf.Max(road,bank)*(1-rock),rock,water>.01f ? .5f+water*.5f : 0f);
        }

        private static Texture2D MakeWeights(List<TreePlacement> trees,List<GrassPatch> grass,
            Mesh grove,Mesh gatehouse,Mesh exposedRock,Mesh lowCover,Mesh landmarks)
        {
            const int size = 1024;
            var texture = new Texture2D(size,size,TextureFormat.RGBA32,false,true)
            {
                name = "GroundWeights",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size*size];
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                    pixels[z*size+x] = Weights(((x+.5f)/size-.5f)*MapSize,((z+.5f)/size-.5f)*MapDepth);
            BakeShadows(trees,pixels,size,grove,gatehouse,exposedRock);
            RasterizeCastShadows(lowCover,pixels,size,62);
            if (landmarks!=null) RasterizeCastShadows(landmarks,pixels,size,83);
            BakeGrassFeet(grass,pixels,size);
            SmoothShadowEdges(pixels,size);
            for (int i=0;i<pixels.Length;i++)
                if (pixels[i].a>=128)
                    pixels[i].a=0;
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static Mesh MakeGround()
        {
            if (activeSample!=null) return MakeAdaptiveBiomeGround();
            const int steps = 240;
            const int stride = steps + 1;
            var vertices = new Vector3[stride*stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new List<int>(steps*steps*6);
            for (int z = 0; z <= steps; z++)
                for (int x = 0; x <= steps; x++)
                {
                    int index = z*stride+x;
                    float u = (float)x/steps, v = (float)z/steps;
                    float px = (u-.5f)*MapSize, pz = (v-.5f)*MapDepth;
                    vertices[index] = new Vector3(px,Height(px,pz),pz);
                    uv[index] = new Vector2(u,v);
                    if (x == steps || z == steps) continue;
                    triangles.Add(index); triangles.Add(index+stride); triangles.Add(index+1);
                    triangles.Add(index+1); triangles.Add(index+stride); triangles.Add(index+stride+1);
                }
            var mesh = new Mesh { name = "Foothills", vertices = vertices, uv = uv, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Mesh MakeAdaptiveBiomeGround()
        {
            const int coarseSteps = AdaptiveCoarseSteps;
            const int steps = coarseSteps*2;
            const int stride = steps+1;
            float stepX = MapSize/steps;
            float stepZ = MapDepth/steps;
            var heights = new float[stride,stride];
            for (int z=0;z<=steps;z++)
                for (int x=0;x<=steps;x++)
                    heights[x,z] = Height(x*stepX-MapSize*.5f,z*stepZ-MapDepth*.5f);

            var refined = new bool[coarseSteps,coarseSteps];
            for (int z=0;z<coarseSteps;z++)
                for (int x=0;x<coarseSteps;x++)
                {
                    int u=x*2,v=z*2;
                    float a=heights[u,v],b=heights[u,v+2],c=heights[u+2,v+2],d=heights[u+2,v];
                    float deviation = Mathf.Max(
                        Mathf.Abs(heights[u+1,v+1]-(b+d)*.5f),
                        Mathf.Abs(heights[u,v+1]-(a+b)*.5f),
                        Mathf.Abs(heights[u+1,v+2]-(b+c)*.5f),
                        Mathf.Abs(heights[u+2,v+1]-(d+c)*.5f),
                        Mathf.Abs(heights[u+1,v]-(a+d)*.5f));
                    refined[x,z] = deviation>.095f;
                }

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var indices = new List<int>();
            var shared = new int[stride,stride];
            int Vertex(int x,int z)
            {
                int existing = shared[x,z];
                if (existing != 0) return existing-1;
                int index = vertices.Count;
                shared[x,z] = index+1;
                vertices.Add(new Vector3(x*stepX-MapSize*.5f,heights[x,z],z*stepZ-MapDepth*.5f));
                uv.Add(new Vector2(x/(float)steps,z/(float)steps));
                int left=Mathf.Max(0,x-1),right=Mathf.Min(steps,x+1);
                int near=Mathf.Max(0,z-1),far=Mathf.Min(steps,z+1);
                normals.Add(new Vector3((heights[left,z]-heights[right,z])/((right-left)*stepX),
                    1f,(heights[x,near]-heights[x,far])/((far-near)*stepZ)).normalized);
                return index;
            }
            void Triangle(int a,int b,int c)
            {
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            bool Fine(int x,int z) => x>=0 && z>=0 && x<coarseSteps && z<coarseSteps && refined[x,z];
            var boundary = new List<int>(8);
            for (int z=0;z<coarseSteps;z++)
                for (int x=0;x<coarseSteps;x++)
                {
                    int u=x*2,v=z*2;
                    bool fine=refined[x,z];
                    int a=Vertex(u,v),b=Vertex(u,v+2),c=Vertex(u+2,v+2),d=Vertex(u+2,v);
                    boundary.Clear();
                    boundary.Add(a);
                    if (fine || Fine(x-1,z)) boundary.Add(Vertex(u,v+1));
                    boundary.Add(b);
                    if (fine || Fine(x,z+1)) boundary.Add(Vertex(u+1,v+2));
                    boundary.Add(c);
                    if (fine || Fine(x+1,z)) boundary.Add(Vertex(u+2,v+1));
                    boundary.Add(d);
                    if (fine || Fine(x,z-1)) boundary.Add(Vertex(u+1,v));
                    if (boundary.Count==4)
                    {
                        Triangle(a,b,d);
                        Triangle(d,b,c);
                        continue;
                    }
                    // Neighbours share every split edge, including transitions to the coarse grid.
                    int center = Vertex(u+1,v+1);
                    for (int edge=0;edge<boundary.Count;edge++)
                        Triangle(center,boundary[edge],boundary[(edge+1)%boundary.Count]);
                }
            var mesh = new Mesh { name = "Foothills" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(indices,0);
            return mesh;
        }

    }
}
