using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        // Transient study only. Reuse production control, masks and RNG. Nothing persisted.
        public static System.Func<string,int,Texture2D> GroundStudy()
        {
            var regions = new[] { Bamboo, RedOasis, RiceCountry, SnowPass }
                .Select((sample, i) => new CombinedRegion(sample, i % 2, i / 2)).ToArray();
            var world = new CombinedLandscape(regions);
            return (key,mode) =>
            {
                var parts = key.Split('-');
                int x = int.Parse(parts[1]), z = int.Parse(parts[2]);
                var region = regions[x / 4 + z / 5 * 2];
                var previous = activeSample;
                try
                {
                    activeSample = region.sample;
                    var tile = AssetDatabase.LoadAssetAtPath<GameObject>($"{CombinedRoot}/{key}/Tile.prefab");
                    var ground = tile.GetComponentsInChildren<MeshFilter>().Single(f =>
                        f.sharedMesh.name is "Terrain" or "Transition terrain" or "Foothills");
                    var bake = new LookBake(ground.sharedMesh, region.tiles[x % 4,z % 5],world);
                    return bake.StudyLand(mode);
                }
                finally { activeSample = previous; }
            };
        }

        public static System.Func<string,GameObject> LandscapeSample(string log)
        {
            var regions=new[] {Bamboo,RedOasis,RiceCountry,SnowPass}
                .Select((sample,i)=>new CombinedRegion(sample,i%2,i/2)).ToArray();
            var world=new CombinedLandscape(regions);
            var areas=world.Footprints;
            using (var writer=new System.IO.StreamWriter(log))
            {
                foreach(var field in areas.Fields) writer.WriteLine("field "+field);
                foreach(var bridge in areas.Crossings) writer.WriteLine("bridge "+bridge);
                foreach(var site in areas.Cities) writer.WriteLine($"city {site.center} r={site.radius}");
                writer.WriteLine("dock "+areas.Dock);
                writer.WriteLine("grades "+areas.Grades.Count);
            }
            return key =>
            {
                var parts=key.Split('-');
                int x=int.Parse(parts[1]), z=int.Parse(parts[2]);
                var region=regions[x/4+z/5*2];
                var previous=activeSample;
                try
                {
                    activeSample=region.sample;
                    var tile=AssetDatabase.LoadAssetAtPath<GameObject>($"{CombinedRoot}/{key}/Tile.prefab");
                    var ground=tile.GetComponentsInChildren<MeshFilter>().Single(f =>
                        f.sharedMesh.name is "Terrain" or "Transition terrain" or "Foothills");
                    var bake=new LookBake(ground.sharedMesh,region.tiles[x%4,z%5],world);
                    return bake.BuildLandscape(tile,ground,null);
                }
                finally { activeSample=previous; }
            };
        }

        private sealed partial class LookBake
        {
            public Texture2D StudyLand(int mode)
            {
                BuildWorldGeometry();
                return BakeLand(mode);
            }
        }
        private sealed partial class GroundNoise
        {
            // Dark to light, sampled at 0, .25, .5, .75, 1 in the original sRGB bake space.
            private static Color[] Ramp(params string[] hex) => hex.Select(s =>
            {
                ColorUtility.TryParseHtmlString("#" + s,out var c);
                return c;
            }).ToArray();

            private static readonly Color[] Sand = Ramp("b07b4f","c59460","d7a972","e5bb86","eeca96");
            private static readonly Color[] Snow = Ramp("9892ae","b9b7ca","d7d3d7","eee6df","fbf4e9");
            private static readonly Color[] Creek = Ramp("60713d","819140","a2a64f","c2ad62","d7b877");
            private static readonly Color[] Rice = Ramp("737637","979245","b2a657","c7ac65","dabd79");

            private static Color Grade(Color[] ramp,float t)
            {
                float x = 4*Mathf.Clamp01(t);
                int i = Mathf.Min(3,(int)x);
                return Color.Lerp(ramp[i],ramp[i+1],x-i);
            }

            public Color Study(Vector2 p,Vector4 w,float green,float frost,int mode)
            {
                bool grade = (mode & 1)!=0;
                bool layer = (mode & 2)!=0;
                float large = Noise(p.x/39,p.y/34)-.5f;
                float medium = Noise(p.x/10,p.y/8)-.5f;
                float gate = Curve(.52f,.75f,Noise(p.x/18+31,p.y/14));
                float broad = Sample(macro,p,256)-.5f;
                float broken = Sample(meadow,p,97)-.5f;
                var warp = p + new Vector2(2.3f*broad,-1.6f*broad);
                float crest = Sample(sand,warp,103)-.5f;
                float drift = Sample(snow,warp,148);
                float lee = layer ? .47f-.64f*large-.15f*medium-.32f*crest*gate-.09f*broad :
                    .35f+.39f*green-.60f*crest-.22f*broad;
                float recess = layer ? .31f-.56f*large-.13f*medium+.16f*(.5f-drift)*gate :
                    .015f+.12f*green+.48f*(1-drift)-.13f*broad;
                float cover = Curve(-.11f,.76f,layer ?
                    .26f+.31f*green+.62f*large+.22f*medium+.12f*broken*gate :
                    green+.24f*broken+.12f*broad);
                var west = new Vector4(w.x,0,w.z,0);
                var grass = grade ? w.x*Grade(Creek,1-cover)+w.z*Grade(Rice,1-cover) :
                    Color.Lerp(LookBake.WorldColor(0,west),LookBake.WorldColor(1,west),cover);
                return grass + (w.y+w.w-frost)*(grade ? Grade(Sand,1-lee) : Color.Lerp(sandLight,sandShade,lee))
                    + frost*(grade ? Grade(Snow,1-recess) : Color.Lerp(snowLight,snowShade,recess));
            }

            public static float Brush(Vector2 p,Vector4 w,float frost,float forest,float elevation)
            {
                float wind = Noise(p.x/2.8f,p.y/.82f-p.x*.18f)-.5f;
                float drift = Noise(p.x/2.6f+elevation*.42f,p.y/1.9f)-.5f;
                float verge = Noise(p.x/1.3f+p.y*.37f,p.y/2.2f+forest)-.5f;
                float gate = Curve(.38f,.68f,Noise(p.x/7+13,p.y/9));
                return gate*(.105f*(w.y+w.w-frost)*wind+.045f*frost*drift+
                    (.15f*w.x+.11f*w.z)*verge*(.42f+forest));
            }
        }
    }
}

