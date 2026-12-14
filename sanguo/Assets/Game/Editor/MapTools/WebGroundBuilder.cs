using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Editor
{
    internal static class WebGroundBuilder
    {
        private const int Width = 96;
        private const int Height = 128;
        private const int FullWidth = Width * 4;
        private const int FullHeight = Height * 4;
        private const string DataMarker = "_typelessdata: ";

        public static string Prepare(string folder, Material original)
        {
            var source = original.GetTexture("_Map") as Texture2D;
            if (!source || source.width != FullWidth || source.height != FullHeight ||
                source.format != TextureFormat.RGBA32 || source.mipmapCount < 3)
                throw new InvalidDataException("Expected 384x512 RGBA32 Land with mip 2 in " + folder);

            string path = folder + "/WebGround.asset";
            var preview = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!preview && File.Exists(path))
                throw new InvalidDataException("Unexpected WebGround asset: " + path);

            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false)
            {
                name = "WebLand",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var paint = new Material(original) { name = "WebGround" };
            try
            {
                texture.SetPixelData(ReadPreview(AssetDatabase.GetAssetPath(source)), 0);
                texture.Apply(false, true);
                if (!preview)
                {
                    paint.SetTexture("_Map", null);
                    AssetDatabase.CreateAsset(paint, path);
                    AssetDatabase.AddObjectToAsset(texture, paint);
                    paint.SetTexture("_Map", texture);
                    EditorUtility.SetDirty(paint);
                    preview = paint;
                }
                else
                {
                    var stored = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().Single();
                    // Update both objects in place to retain the file GUID and subasset IDs.
                    EditorUtility.CopySerializedIfDifferent(texture, stored);
                    paint.SetTexture("_Map", stored);
                    EditorUtility.CopySerializedIfDifferent(paint, preview);
                }
                AssetDatabase.SaveAssetIfDirty(preview);
                if (preview.GetTexture("_Map") == source || AssetDatabase.GetDependencies(path)
                    .Contains(folder + "/Land.asset"))
                    throw new InvalidDataException("Full Land leaked into WebGround: " + path);
                return path;
            }
            finally
            {
                if (!EditorUtility.IsPersistent(texture)) Object.DestroyImmediate(texture);
                if (!EditorUtility.IsPersistent(paint)) Object.DestroyImmediate(paint);
            }
        }

        private static byte[] ReadPreview(string path)
        {
            // Land is non-readable at runtime. Read the existing sRGB mip bytes without
            // GPU readback or conversion of the alpha channel (water and gravel data).
            string yaml = File.ReadAllText(path);
            int marker = yaml.IndexOf(DataMarker, StringComparison.Ordinal);
            int data = marker + DataMarker.Length;
            const int mip2 = FullWidth * FullHeight + (FullWidth / 2) * (FullHeight / 2);
            if (marker < 0 || yaml.Length - data < 8 * (mip2 + Width * Height))
                throw new InvalidDataException("Missing inline Land mip data: " + path);

            var pixels = new byte[Width * Height * 4];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int dest = y * Width + x;
                int src = mip2 + dest;
                // Neighbouring tiles have identical mip-0 borders, but their baked mip
                // interiors differ. Preserve shared samples and all four original corners.
                if (x == 0 || x == Width - 1 || y == 0 || y == Height - 1)
                {
                    int sx = x == 0 ? 0 : x == Width - 1 ? FullWidth - 1 : x * 4 + 2;
                    int sy = y == 0 ? 0 : y == Height - 1 ? FullHeight - 1 : y * 4 + 2;
                    src = sy * FullWidth + sx;
                }
                for (int c = 0; c < 4; c++)
                {
                    int offset = data + src * 8 + c * 2;
                    pixels[dest * 4 + c] = (byte)(Hex(yaml[offset]) * 16 + Hex(yaml[offset + 1]));
                }
            }
            return pixels;
        }

        private static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            throw new InvalidDataException("Invalid Land pixel data");
        }
    }
}
