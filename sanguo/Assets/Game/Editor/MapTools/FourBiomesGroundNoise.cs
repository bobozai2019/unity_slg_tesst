using System.IO;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        // One set of CPU-only fields per world bake. Never attach the source maps
        // to a material or keep a Unity object alive between editor operations.
        private sealed partial class GroundNoise
        {
            private const int Size = 512;
            private const string Folder = "../../asset-sources/Terrain/FourBiomesWorld/GroundNoise";
            private readonly byte[] macro = Load("Macro");
            private readonly byte[] meadow = Load("Meadow");
            private readonly byte[] snow = Load("Snow");
            private readonly byte[] sand = Load("Sand");
            private readonly byte[] rock = Load("Rock");

            private static byte[] Load(string name)
            {
                string path = Path.Combine(Application.dataPath, Folder, name + ".png");
                var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    if (!source.LoadImage(File.ReadAllBytes(path)) || source.width != Size || source.height != Size)
                        throw new InvalidDataException("Expected a 512 x 512 ground field at " + path);
                    Color32[] rgba = source.GetPixels32();
                    var data = new byte[Size * Size];
                    for (int i = 0; i < data.Length; i++) data[i] = rgba[i].r;
                    return data;
                }
                finally { Object.DestroyImmediate(source); }
            }

            // Repeat across both axes, including the bilinear footprint at a wrap.
            private static float Sample(byte[] field, Vector2 point, float period)
            {
                float x = point.x * (Size / period) - .5f, z = point.y * (Size / period) - .5f;
                int i = Mathf.FloorToInt(x), j = Mathf.FloorToInt(z);
                int left = i & (Size - 1), right = (i + 1) & (Size - 1);
                int bottom = (j & (Size - 1)) * Size, top = ((j + 1) & (Size - 1)) * Size;
                float a = Mathf.LerpUnclamped(field[bottom + left], field[bottom + right], x - i);
                float b = Mathf.LerpUnclamped(field[top + left], field[top + right], x - i);
                return Mathf.LerpUnclamped(a, b, z - j) / 255f;
            }

            public float RockTone(Vector2 point) => Sample(rock, point, 91f) - .5f;

            public Color Ground(Vector2 point, Vector4 weights, float green, out float frost)
            {
                frost = 0f;
                float broad = Sample(macro, point, 256f) - .5f;
                float broken = Sample(meadow, point, 97f) - .5f;
                float east = weights.y + weights.w;
                Color color = Color.clear;
                if (east < 1f)
                {
                    float cover = Curve(-.11f, .76f, green + .24f * broken + .12f * broad);
                    Vector4 west = new Vector4(weights.x, 0, weights.z, 0);
                    color = Color.Lerp(LookBake.WorldColor(0, west), LookBake.WorldColor(1, west), cover);
                }
                if (east <= 0f) return color;

                // Keep the eastern pair's combined contribution and the original
                // terrain, water and road weights. Only the dry paint changes.
                float split = Curve(.32f, .68f, weights.w / east + .14f * broad + .12f * broken);
                frost = Mathf.Lerp(weights.w, east * split, east);
                Vector2 warped = point + new Vector2(2.3f * broad, -1.6f * broad);
                if (frost > 0f)
                {
                    float drift = Sample(snow, warped, 148f);
                    float recess = .015f + .12f * green + .48f * (1 - drift) - .13f * broad;
                    color += Color.Lerp(snowLight, snowShade, recess) * frost;
                }
                if (east > frost)
                {
                    float crest = Sample(sand, warped, 103f);
                    float lee = .35f + .39f * green + .60f * (.5f - crest) - .22f * broad;
                    color += Color.Lerp(sandLight, sandShade, lee) * (east - frost);
                }
                return color;
            }

            private static readonly Color snowLight = new Color32(243, 247, 250, 255);
            private static readonly Color snowShade = new Color32(156, 185, 211, 255);
            private static readonly Color sandLight = new Color32(242, 184, 107, 255);
            private static readonly Color sandShade = new Color32(183, 105, 48, 255);
        }
    }
}
