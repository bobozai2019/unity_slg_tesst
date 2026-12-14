using System.IO;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        // R is terrain brushwork. G/B/A encode pebble tone, contact shade and coverage.
        private static Texture2D BakeGravelBrush()
        {
            const int size = 512;
            var ink = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            string path = Path.Combine(Application.dataPath, "..", Assets, "MeadowSurfaceInk.png");
            if (!ink.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException(path);
            var pixels = new Color32[size * size];
            for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                float value = ink.GetPixelBilinear((i + .5f) / size, (j + .5f) / size).grayscale;
                pixels[j * size + i] = new Color(value, 0, 0, 0);
            }
            Object.DestroyImmediate(ink);

            var seed = new System.Random(7257);
            for (int k = 0; k < 57; k++)
            {
                var center = new Vector2(seed.Next(size), seed.Next(size));
                int count = seed.Next(3, 9);
                for (int p = 0; p < count; p++)
                {
                    float r = Range(seed, 2.9f, p == 0 ? 11.7f : 7.3f);
                    var at = center + new Vector2(Range(seed, -22, 22), Range(seed, -15, 15));
                    var stone = new BakedPebble(at, r, Range(seed, 0, 6.28f), 0, Range(seed, .69f, 1.25f));
                    int extent = Mathf.CeilToInt(r * 1.5f);
                    for (int j = (int)at.y - extent; j <= at.y + extent; j++)
                    for (int i = (int)at.x - extent; i <= at.x + extent; i++)
                    {
                        var offset = new Vector2(i, j) - at;
                        EvaluatePebble(stone, offset, new Vector2(-.54f, -.34f)*r, out float tone, out float shade);
                        // Wrap the stamps across both seams of the repeat texture.
                        int index = ((j + size) % size) * size + (i + size) % size;
                        Color c = pixels[index];
                        c.b = Mathf.Max(c.b, shade);
                        if (tone > 0)
                        {
                            c.g = tone;
                            c.a = 1;
                        }
                        pixels[index] = c;
                    }
                }
            }
            var brush = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Surface detail",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 2
            };
            brush.SetPixels32(pixels);
            brush.Apply(true, true);
            return brush;
        }

        private sealed partial class LookBake
        {
            private readonly float[] gravelSites = new float[W * H];

            private void GravelPatch(float x, float z, float radius)
            {
                for (int j = Iz(z - radius); j <= Iz(z + radius); j++)
                for (int i = Ix(x - radius); i <= Ix(x + radius); i++)
                {
                    float dx = (X(i) - x) / radius;
                    float dz = (Z(j) - z) / radius;
                    int at = j * W + i;
                    gravelSites[at] = Mathf.Max(gravelSites[at], 1 - Curve(.15f, 1f, dx * dx + dz * dz));
                }
            }
        }
    }
}
