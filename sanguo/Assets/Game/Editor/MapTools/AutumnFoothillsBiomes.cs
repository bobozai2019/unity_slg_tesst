using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed class BiomeSample
        {
            public string Id;
            public bool Snow;
            public int WaterLayout;
            public Vector4 Creek;
            public float CreekMinorFrequency;
            public Vector2 Fort;
            public Vector4[] Ridges;
            public Vector4[] Groves;
            public Vector4[] Meadows;
            public string Scene => $"Assets/Game/Scenes/{Id}.unity";
        }

        private static readonly BiomeSample Bamboo = new BiomeSample
        {
            Id="BambooCreekValley",
            Creek=new Vector4(-12f,7.3f,.078f,2.9f),
            CreekMinorFrequency=.147f,
            Fort=new Vector2(12f,-9f),
            Ridges=new[] { new Vector4(-29,14,14,17), new Vector4(-40,22,13,19), new Vector4(-45,29,12,17),
                new Vector4(35,-30,16,17),new Vector4(42,43,15,21),new Vector4(-48,-36,12,16) },
            Groves=new[] { new Vector4(-19,35,26,15),new Vector4(22,39,20,12),new Vector4(-39,-19,17,13),
                new Vector4(34,8,15,16),new Vector4(31,-36,22,14),new Vector4(-27,-49,20,21),
                new Vector4(-49,61,19,25),new Vector4(35,69,24,16),new Vector4(-43,-69,18,23) },
            Meadows=new[] { new Vector4(-12,9,14,9),new Vector4(-17,-20,11,7),new Vector4(23,18,12,8),
                new Vector4(-30,34,16,11),new Vector4(17,-34,15,9),new Vector4(32,-2,11,7),new Vector4(-21,-54,11,12) }
        };

        private static readonly BiomeSample SnowPass = new BiomeSample
        {
            Id="SnowboundMountainPass",Snow=true,
            Creek=new Vector4(-28,8.7f,.065f,3.1f),
            CreekMinorFrequency=.14f,
            Fort=new Vector2(9,-6),
            Ridges=new[] { new Vector4(-16,31,12,17),new Vector4(-44,44,13,17),new Vector4(23,33,16,15),
                new Vector4(41,42,18,18),new Vector4(-43,-25,13,16),new Vector4(35,-30,14,12),
                new Vector4(-42,65,14,17),new Vector4(41,63,16,19) },
            Groves=new[] { new Vector4(-22,35,17,11),new Vector4(20,37,16,13),new Vector4(-32,-12,12,12),
                new Vector4(31,0,12,14),new Vector4(18,-29,14,12),new Vector4(-36,-43,17,13),
                new Vector4(-44,53,14,20),new Vector4(32,66,23,18),new Vector4(34,-66,22,16) },
            Meadows=new[] { new Vector4(-7,-22,9,7),new Vector4(13,-20,13,7),new Vector4(12,16,12,14),
                new Vector4(-26,29,8,16),new Vector4(29,38,10,9),new Vector4(-36,-4,11,12) }
        };

        private static BiomeSample activeSample;
        private static string SampleAssets => activeSample==null ? Assets : "Assets/Game/Content/Biomes/"+activeSample.Id;
        private static bool IsSnow => activeSample?.Snow==true;
        private static bool IsRiceCountry => activeSample?.WaterLayout==1;
        private static bool IsOasis => activeSample?.WaterLayout==2;
        private static Vector4 CreekParameters => activeSample?.Creek ??
            new Vector4(CreekCenter,CreekBend,CreekFrequency,CreekSmallBend);
        private static float MinorCreekFrequency => activeSample?.CreekMinorFrequency ?? CreekSmallFrequency;
        private static Vector2 FortLocation => activeSample?.Fort ?? new Vector2(7,-14);

        [MenuItem("Sanguo/Map Workshop/Create Bamboo Creek Valley")]
        public static void BuildBambooCreekValley() => BuildSample(Bamboo);

        [MenuItem("Sanguo/Map Workshop/Create Snowbound Mountain Pass")]
        public static void BuildSnowboundMountainPass() => BuildSample(SnowPass);

        public static void BuildReferenceBiomes()
        {
            BuildBambooCreekValley();
            BuildSnowboundMountainPass();
            string output=Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE_DETAILS");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            foreach (BiomeSample sample in new[] { Bamboo,SnowPass })
            {
                EditorSceneManager.OpenScene(sample.Scene);
                Camera camera=Camera.main;
                CaptureFrame(camera,Path.Combine(output,sample.Id+"-portrait.png"));
                CaptureFrame(camera,Path.Combine(output,sample.Id+"-overview.png"),1350,900);
            }
        }

        public static void BuildReferenceBiomePreviews()
        {
            string output=Environment.GetEnvironmentVariable("SANGUO_REFERENCE_BIOMES_WEB");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set SANGUO_REFERENCE_BIOMES_WEB to the builds directory.");
            Directory.CreateDirectory(output);
            BuildReferenceBiomes();
            BuildWebScene(Path.Combine(output,Bamboo.Id),Bamboo.Scene);
            BuildWebScene(Path.Combine(output,SnowPass.Id),SnowPass.Scene);
        }

        private static float CreekAxisAt(float z)
        {
            Vector4 creek=CreekParameters;
            return creek.x+Mathf.Sin(z*creek.z)*creek.y+Mathf.Sin(z*MinorCreekFrequency)*creek.w;
        }

        private static float BiomeCreekHalfWidth(float z)
            => 1.86f + .37f*Mathf.Sin(z*.22f) + .19f*Mathf.Sin(z*.69f+1.7f);

        private static float BiomeShore(float x,float z)
        {
            if (IsOasis)
            {
                float u = (x-OasisPool.x)/OasisPool.z;
                float v = (z-OasisPool.y)/OasisPool.w;
                float angle = Mathf.Atan2(v,u+.0001f);
                float edge = 1f+.081f*Mathf.Sin(4f*angle+.44f)+.045f*Mathf.Sin(7f*angle-.52f);
                return (Mathf.Sqrt(u*u+v*v)-edge)*OasisPool.z;
            }
            if (IsRiceCountry)
            {
                float first = Mathf.Abs(x-CreekAxisAt(z))-RiceChannelWidth(z);
                float second = Mathf.Abs(x-RiceSecondChannel(z))-(RiceSecondary.z+RiceSecondary.w*Mathf.Sin(z*.11f));
                return Mathf.Min(first,second);
            }
            return Creek(x,z)-BiomeCreekHalfWidth(z);
        }

        private static Color BiomeWeights(float x, float z, float ridge)
        {
            float driftX = (Noise(x*.17f+17f,z*.21f)-.5f)*8f;
            float driftZ = (Noise(x*.23f,z*.16f+13f)-.5f)*7f;
            float wash = Noise((x+driftX)*.086f,(z+driftZ)*.095f);
            float broken = Noise(x*.44f+z*.12f,z*.32f)-.5f;
            float local = 0f;
            foreach (Vector4 region in activeSample.Meadows)
            {
                float dx = (x-region.x+driftX)/region.z;
                float dz = (z-region.y+driftZ)/region.w;
                local = Mathf.Max(local,1-Curve(.24f,1.28f,Mathf.Sqrt(dx*dx+dz*dz)));
            }

            float shore = BiomeShore(x,z);
            float floodplain = (1-Curve(.1f,5.5f,shore))*Curve(-.2f,.7f,shore);
            float field = wash*.72f+local*.26f+broken*.24f;
            float cover = IsSnow
                ? .15f+.49f*Curve(.23f,.72f,field)+floodplain*.12f
                : .08f+.83f*Curve(.26f,.63f,field+floodplain*.2f);
            if (IsOasis) cover = .12f+field*.18f+floodplain*.61f;
            cover *= Mathf.Lerp(IsSnow ? .78f : .81f,1f,Curve(.41f,1.13f,ridge));

            float d = BiomeRoadDistance(x,z);
            float width = (IsSnow ? 1.80f : 2.08f)+.27f*Mathf.Sin(z*.34f)+broken*.96f;
            float core = 1-Curve(width*.47f,width*1.25f,d);
            float track = (1-Curve(.085f,.36f,Mathf.Abs(d-width*.45f)))
                *Mathf.Lerp(.60f,1f,Noise(x*.2f,z*.52f));
            float rock = BiomeCliff(x,z)*Curve(.27f,2.2f,shore);
            float road = core*(.71f+track*.26f)*(1-rock);
            return new Color(Mathf.Clamp01(cover),road,rock,shore < .05f ? .55f : 0f);
        }

        private static float BiomeRoadCenter(float z)
            => (IsSnow ? -5f : 3f)+5.4f*Mathf.Sin((z+2f)*.067f)+2.6f*Mathf.Sin(z*.122f);

        private static float BiomeRoadDistance(float x,float z)
        {
            if (IsRiceCountry || IsOasis) return SeasonalRoadDistance(x,z);
            float main=Mathf.Abs(x-BiomeRoadCenter(z));
            float bridge=Mathf.Abs(z-BridgeZ(x));
            if (!IsSnow && x<=BiomeRoadCenter(z)+.5f)
                main=Mathf.Min(main,bridge);
            if (x>=BiomeRoadCenter(z) && x<=52f)
            {
                float side=Mathf.Abs(z-(-18f+(x-3)*.43f+3.1f*Mathf.Sin(x*.16f)));
                main=Mathf.Min(main,side);
            }
            return main;
        }

        private static float BridgeZ(float x) => -5f+Mathf.Sin((x+12)*.12f)*3.4f;

        private static float BiomeRidge(float x,float z)
        {
            float nearest=10f;
            foreach (Vector4 ridge in activeSample.Ridges)
                nearest=Mathf.Min(nearest,BiomeRidgeDistance(x,z,ridge));
            return nearest;
        }

        private static float BiomeRidgeDistance(float x,float z,Vector4 ridge)
        {
            float u = (x-ridge.x+.23f*(z-ridge.y))/ridge.z;
            float v = (z-ridge.y)/ridge.w;
            float a = Mathf.Abs(u*.9239f+v*.3827f);
            float b = Mathf.Abs(v*.9239f-u*.3827f);
            float c = Mathf.Abs(u*.3827f+v*.9239f);
            float d = Mathf.Abs(v*.3827f-u*.9239f);
            float perimeter = Mathf.Max(Mathf.Max(a,b),Mathf.Max(c,d));
            return perimeter+.096f*(Noise(x*.24f,z*.25f)-.5f)+.18f*(Noise(x*.13f,z*.11f)-.5f);
        }

        private static float BiomeShelf(float x,float z)
        {
            float height=0f;
            for (int i=0;i<activeSample.Ridges.Length;i++)
            {
                Vector4 r=activeSample.Ridges[i];
                float d=BiomeRidgeDistance(x,z,r);
                float outer=(1-Curve(.70f,.86f,d))*((i==0 || i==2) ? 1.15f : .85f);
                float top=(1-Curve(.42f,.54f,d))*(IsSnow ? .31f : .37f);
                height=Mathf.Max(height,outer+top);
            }
            return height*(.35f+.65f*Curve(.9f,3.8f,BiomeRoadDistance(x,z)));
        }

        private static float BiomeCliff(float x,float z)
        {
            float rock=0;
            foreach (Vector4 r in activeSample.Ridges)
            {
                float d=BiomeRidgeDistance(x,z,r);
                float outside=Curve(.68f,.735f,d)*(1-Curve(.85f,.96f,d));
                float upper=Curve(.40f,.445f,d)*(1-Curve(.535f,.59f,d));
                rock=Mathf.Max(rock,Mathf.Max(outside,upper*.87f));
            }
            return rock*Curve(.95f,3.0f,BiomeRoadDistance(x,z));
        }

        private static void ConfigureBiomeGround(Material material)
        {
            material.SetColor("_Dry",IsSnow ? new Color(.93f,.881f,.863f) : new Color(.791f,.653f,.363f));
            material.SetColor("_Grass",IsSnow ? new Color(.85f,.835f,.855f) : new Color(.52f,.55f,.295f));
            material.SetColor("_Road",IsSnow ? new Color(.842f,.753f,.676f) : new Color(.86f,.685f,.411f));
            material.SetColor("_Rock",IsSnow ? new Color(.61f,.57f,.56f) : new Color(.60f,.51f,.39f));
            material.SetColor("_Water",IsSnow ? new Color(.526f,.611f,.679f) : new Color(.444f,.546f,.427f));
            material.SetFloat("_ReferenceGround",1f);
            material.SetFloat("_SnowBiome",IsSnow ? 1f : 0f);
            material.SetFloat("_WaterLayout",activeSample.WaterLayout);
            if (IsRiceCountry || IsOasis) ConfigureSeasonalGround(material);
        }

        private static List<TreePlacement> PlanBiomeTrees()
        {
            var random=new System.Random(IsSnow ? 2394 : 9812);
            var result=new List<TreePlacement>();
            foreach (Vector4 grove in activeSample.Groves)
                for (int i=0;i<(IsOasis ? 38 : IsRiceCountry ? 67 : IsSnow ? 56 : 94);i++)
                {
                    float a=Range(random,0,Mathf.PI*2), radius=Mathf.Sqrt(Range(random,0,1));
                    var p=new Vector2(grove.x+Mathf.Cos(a)*grove.z*radius,grove.y+Mathf.Sin(a)*grove.w*radius);
                    if (Mathf.Abs(p.x)>63f || Mathf.Abs(p.y)>92f ||
                        BiomeRoadDistance(p.x,p.y)<2.05f ||
                        ((IsRiceCountry || IsOasis) ? BiomeShore(p.x,p.y)<1f : Creek(p.x,p.y)<3.05f) ||
                        (IsRiceCountry && InRicePaddy(p)) ||
                        (p-FortLocation).sqrMagnitude<44f || BiomeCliff(p.x,p.y)>.42f ||
                        result.Exists(tree=>(tree.Point-p).sqrMagnitude<(IsSnow ? 4.1f : 2.65f)))
                        continue;
                    float h=IsOasis ? Range(random,2.8f,5.5f) : IsSnow ? Range(random,2.5f,6.1f) : Range(random,3.4f,6.9f);
                    result.Add(new TreePlacement(p,h,a,random.Next(5)));
                }
            return result;
        }

        private static Mesh MakeBiomeEscarpment()
        {
            var shape=new FacetedMesh();
            var random=new System.Random(IsSnow ? 145 : 229);
            foreach (Vector4 ridge in activeSample.Ridges)
                AddEscarpment(shape,random,new Vector2(ridge.x,ridge.y),new Vector2(ridge.z,ridge.w),17,false);
            return shape.ToMesh("AutumnEscarpments");
        }
    }
}
