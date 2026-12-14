using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Sanguo.Editor
{
    public sealed class WindowsQuitGuardBuildCheck : IPreprocessBuildWithReport
    {
        public const string PluginPath = "Assets/Game/Runtime/Platform/Plugins/x86_64/SanguoWindowGuard.dll";
        private static readonly BuildTarget[] ExcludedTargets =
        {
            BuildTarget.StandaloneWindows,
            BuildTarget.StandaloneOSX,
            BuildTarget.StandaloneLinux64,
            BuildTarget.Android,
            BuildTarget.iOS,
            BuildTarget.WebGL
        };
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform == BuildTarget.StandaloneWindows64)
                ValidateNativeArtifact();
        }

        [MenuItem("Sanguo/Platform/Configure Windows Quit Guard")]
        public static void ConfigureImporter()
        {
            AssetDatabase.ImportAsset(PluginPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
            if (importer == null)
                throw new InvalidOperationException("Build the Windows quit guard DLL first");
            importer.SetCompatibleWithAnyPlatform(false);
            importer.SetCompatibleWithEditor(false);
            importer.isPreloaded = true;
            foreach (var target in ExcludedTargets)
                importer.SetCompatibleWithPlatform(target, false);
            importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
            importer.SetPlatformData(BuildTarget.StandaloneWindows64, "CPU", "x86_64");
            importer.SaveAndReimport();
            foreach (string fixture in new[]
            {
                "WindowsQuitProbe.cpp",
                "WindowsQuitGuardContract.cpp"
            }

            )
            {
                var probe = AssetImporter.GetAtPath("Assets/Game/Tests/Fixtures/Native/" + fixture) as PluginImporter;
                if (probe == null)
                    continue;
                probe.SetCompatibleWithAnyPlatform(false);
                probe.SetCompatibleWithEditor(false);
                foreach (var target in new[]
                {
                    BuildTarget.StandaloneWindows64,
                    BuildTarget.StandaloneWindows,
                    BuildTarget.StandaloneOSX,
                    BuildTarget.StandaloneLinux64,
                    BuildTarget.Android,
                    BuildTarget.iOS,
                    BuildTarget.WebGL
                }

                )
                    probe.SetCompatibleWithPlatform(target, false);
                probe.SaveAndReimport();
            }

            ValidateNativeArtifact();
        }

        public static void ValidateNativeArtifact()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string source = Path.Combine(root, "asset-sources/Platform/WindowsQuitGuard/WindowsQuitGuard.cpp");
            string receiptPath = Path.Combine(root, "asset-sources/Platform/WindowsQuitGuard/build-receipt.json");
            string binary = Path.Combine(Application.dataPath, "../", PluginPath);
            if (!File.Exists(source) || !File.Exists(receiptPath) || !File.Exists(binary))
                throw new BuildFailedException("Missing Windows quit guard artifact. Run asset-sources/Platform/WindowsQuitGuard/Build.ps1.");
            var receipt = JsonUtility.FromJson<Receipt>(File.ReadAllText(receiptPath));
            if (receipt == null || receipt.schemaVersion != 1 || receipt.sourceSha256 != Hash(source) || receipt.binarySha256 != Hash(binary))
                throw new BuildFailedException("Windows quit guard source/binary differs from build receipt. Rebuild and configure it before building a player.");
            var importer = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
            if (importer == null || importer.GetCompatibleWithAnyPlatform() || importer.GetCompatibleWithEditor() || !importer.isPreloaded || !importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64))
                throw new BuildFailedException("Configure the Windows quit guard for Windows x86_64 only.");
            foreach (var target in ExcludedTargets)
                if (importer.GetCompatibleWithPlatform(target))
                    throw new BuildFailedException("Windows quit guard must be excluded from " + target);
        }

        private static string Hash(string path)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        [Serializable]
        private sealed class Receipt
        {
            public int schemaVersion;
            public string sourceSha256, binarySha256;
        }
    }
}
