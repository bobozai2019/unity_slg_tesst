using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static class FrontierArtImport
    {
        private const string Directory = "Assets/Game/Content/Shared/Frontier/Resources/FourBiomesFrontier/";

        [MenuItem("Sanguo/Art/Prepare Frontier")]
        public static void Prepare()
        {
            PrepareRegion("Frontier");
            PrepareRegions();
        }

        [MenuItem("Sanguo/Art/Prepare Regional Cities")]
        public static void PrepareRegions()
        {
            foreach (string key in new[] { "Snow", "Dune", "Grove" })
                PrepareRegion(key);
        }

        public static void PrepareRegion(string key)
        {
            if (key is not ("Frontier" or "Snow" or "Dune" or "Grove"))
                throw new System.ArgumentOutOfRangeException(nameof(key));
            string path = Directory + key + ".fbx";
            string atlas = Directory + key + "Paint.png";
            var model = AssetImporter.GetAtPath(path) as ModelImporter
                ?? throw new System.IO.FileNotFoundException(path);
            var texture = AssetImporter.GetAtPath(atlas) as TextureImporter
                ?? throw new System.IO.FileNotFoundException(atlas);
            // FrontierView projects a private copy onto the current ground surface at deployment.
            model.isReadable = true;
            model.importAnimation = false;
            model.addCollider = false;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            model.importNormals = ModelImporterNormals.None;
            model.importTangents = ModelImporterTangents.None;
            model.SaveAndReimport();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Mesh mesh)
                    Debug.Log($"{key} mesh {mesh.name} vertices={mesh.vertexCount} tris={mesh.GetIndexCount(0)/3} " +
                              $"bounds={mesh.bounds} color={mesh.colors[0]} uv={mesh.uv.Length}");
            }

            if (key != "Frontier")
                texture.textureType = TextureImporterType.Default;
            texture.sRGBTexture = true;
            texture.isReadable = false;
            texture.alphaSource = TextureImporterAlphaSource.None;
            texture.mipmapEnabled = true;
            texture.maxTextureSize = 1024;
            texture.filterMode = FilterMode.Trilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 2;
            texture.textureCompression = TextureImporterCompression.CompressedHQ;
            texture.SaveAndReimport();
        }
    }
}
