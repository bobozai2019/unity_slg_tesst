using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static readonly Vector4 RiceWidth = new Vector4(5.3f,1.05f,.13f,.40f);
        private static readonly Vector4 RiceSecondary = new Vector4(36f,.054f,4.65f,.85f);
        private static readonly Vector4 OasisPool = new Vector4(-19f,-9f,7.6f,8.2f);
        private const float StoneCrossing = 14f;
        private const float TimberCrossing = -17f;

        private static readonly BiomeSample RiceCountry = new BiomeSample
        {
            Id="AutumnRiceWaterways", WaterLayout=1,
            Creek=new Vector4(-15f,10f,.071f,2.7f), CreekMinorFrequency=.162f,
            Fort=new Vector2(8f,1f),
            Ridges=new[] { new Vector4(-39f,-10f,13f,18f),new Vector4(-47f,-27f,11f,16f),
                new Vector4(46f,-46f,16f,18f),new Vector4(39f,59f,14f,22f),new Vector4(-54f,60f,13f,21f) },
            Groves=new[] { new Vector4(-33f,27f,14f,10f),new Vector4(-21f,-22f,13f,12f),
                new Vector4(8f,34f,14f,11f),new Vector4(32f,24f,15f,11f),new Vector4(9f,-33f,15f,9f),
                new Vector4(44f,-25f,12f,12f),new Vector4(-46f,-41f,12f,10f),new Vector4(28f,60f,12f,11f) },
            Meadows=new[] { new Vector4(-38f,12f,13f,24f),new Vector4(4f,12f,11f,18f),
                new Vector4(13f,-25f,16f,14f),new Vector4(38f,35f,13f,18f),new Vector4(-42f,-28f,16f,14f),
                new Vector4(9f,39f,17f,13f) }
        };

        private static readonly BiomeSample RedOasis = new BiomeSample
        {
            Id="RedMesaOasis", WaterLayout=2, Creek=new Vector4(0f,0f,0f,0f), CreekMinorFrequency=0f,
            Fort=new Vector2(12f,7f),
            Ridges=new[] { new Vector4(-20f,27f,18f,11f),new Vector4(-35f,33f,18f,13f),
                new Vector4(-41f,9f,15f,18f),new Vector4(29f,-29f,20f,14f),new Vector4(43f,-40f,16f,17f),
                new Vector4(45f,42f,16f,14f),new Vector4(-42f,-26f,10f,15f) },
            Groves=new[] { new Vector4(-21f,-9f,12f,11f),new Vector4(-32f,-18f,6f,6f),
                new Vector4(-6f,-16f,6f,4f),new Vector4(33f,-32f,8f,5f) },
            Meadows=new[] { new Vector4(-19f,-9f,13f,14f),new Vector4(-40f,6f,12f,12f),new Vector4(34f,-33f,14f,12f) }
        };

        private static readonly Vector4[] RicePaddies =
        {
            new Vector4(-37f,28f,8f,6f),new Vector4(18f,-29f,8f,6f),
            new Vector4(-15f,-33f,8f,6f),new Vector4(21f,28f,8f,6f),
            new Vector4(41f,-24f,8f,6f)
        };

        [MenuItem("Sanguo/Map Workshop/Create Rice Country and Red Oasis")]
        public static void BuildSeasonalWaterBiomes() => BuildSeasonalMaps(null);

        public static void BuildSeasonalWaterPreviews()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_REFERENCE_BIOMES_WEB");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Set SANGUO_REFERENCE_BIOMES_WEB.");
            BuildSeasonalMaps(output);
        }

        private static void BuildSeasonalMaps(string output)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string capture = Environment.GetEnvironmentVariable("SANGUO_FOOTHILLS_CAPTURE_DETAILS");
            foreach (BiomeSample profile in new[] { RiceCountry,RedOasis })
            {
                BuildSample(profile);
                if (!string.IsNullOrWhiteSpace(capture))
                {
                    Directory.CreateDirectory(capture);
                    CaptureFrame(Camera.main,Path.Combine(capture,profile.Id+"-portrait.png"));
                    CaptureFrame(Camera.main,Path.Combine(capture,profile.Id+"-overview.png"),1350,900);
                }
                BuildExpandedBiome(profile,output==null ? null : Path.Combine(output,profile.Id));
            }
        }

        private static float RiceChannelWidth(float z) =>
            RiceWidth.x+RiceWidth.y*Mathf.Sin(z*RiceWidth.z)+RiceWidth.w*Mathf.Sin(z*.41f);

        private static float RiceSecondChannel(float z) =>
            CreekAxisAt(z)+RiceSecondary.x+7.4f*Mathf.Sin(z*RiceSecondary.y);

        private static bool InRicePaddy(Vector2 point)
        {
            foreach (Vector4 plot in RicePaddies)
                if (Mathf.Abs(point.x-plot.x)<plot.z*.5f+.8f && Mathf.Abs(point.y-plot.y)<plot.w*.5f+.8f)
                    return true;
            return false;
        }

        private static float SeasonalRoadDistance(float x,float z)
        {
            if (IsRiceCountry)
            {
                float spine = Mathf.Abs(x-(2f+4.7f*Mathf.Sin(z*.061f)));
                float west = x<7f ? Mathf.Abs(z-(StoneCrossing+2.9f*Mathf.Sin((x+6f)*.083f))) : 99f;
                float east = x>0f ? Mathf.Abs(z-(TimberCrossing+2.6f*Mathf.Sin((x-10f)*.092f))) : 99f;
                // At the crossings the final road segment follows the bridge deck straight across each channel.
                if (Mathf.Abs(x-CreekAxisAt(StoneCrossing))<9f) west = Mathf.Abs(z-StoneCrossing);
                if (Mathf.Abs(x-RiceSecondChannel(TimberCrossing))<9f) east = Mathf.Abs(z-TimberCrossing);
                return Mathf.Min(spine,Mathf.Min(west,east));
            }
            float main = Mathf.Abs(x-(8f+9f*Mathf.Sin((z-2f)*.045f)));
            float ridgeRoad = x<13f ? Mathf.Abs(z-(12f+7f*Mathf.Sin((x+9f)*.048f))) : 99f;
            float tradeRoad = Mathf.Abs(z-(-30f+7f*Mathf.Sin((x-5f)*.055f)+.21f*x));
            return Mathf.Min(main,Mathf.Min(ridgeRoad,tradeRoad));
        }

        private static void ConfigureSeasonalGround(Material material)
        {
            material.SetVector("_RiceWidth",RiceWidth);
            material.SetVector("_RiverBranch",RiceSecondary);
            material.SetVector("_OasisPool",OasisPool);
            if (IsRiceCountry)
            {
                material.SetColor("_Dry",new Color(.722f,.648f,.375f));
                material.SetColor("_Grass",new Color(.55f,.59f,.335f));
                material.SetColor("_Road",new Color(.89f,.733f,.47f));
                material.SetColor("_Rock",new Color(.57f,.455f,.341f));
                material.SetColor("_Water",new Color(.348f,.515f,.435f));
                return;
            }
            material.SetColor("_Dry",new Color(.87f,.617f,.355f));
            material.SetColor("_Grass",new Color(.67f,.63f,.36f));
            material.SetColor("_Road",new Color(.94f,.69f,.423f));
            material.SetColor("_Rock",new Color(.704f,.454f,.292f));
            material.SetColor("_Water",new Color(.285f,.515f,.413f));
        }
    }
}
