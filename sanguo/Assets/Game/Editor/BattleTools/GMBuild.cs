using System;
using System.IO;
using Sanguo.Presentation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sanguo.Editor
{
    public sealed class GMBuild : IProcessSceneWithReport
    {
        internal static bool Including { get; private set; }
        public int callbackOrder => 100;

        [MenuItem("Sanguo/GM/Play Isolated City")]
        public static void PlaySandbox()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (SceneManager.GetActiveScene().path != "Assets/Game/Scenes/FourBiomesWorld.unity")
                throw new InvalidOperationException("请先打开 FourBiomesWorld");
            SessionState.SetBool("Sanguo.GM.Sandbox", true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void ResetOnExit()
        {
            EditorApplication.playModeStateChanged += mode =>
            {
                if (mode == PlayModeStateChange.EnteredEditMode) SessionState.EraseBool("Sanguo.GM.Sandbox");
            };
        }

        [MenuItem("Sanguo/GM/Build World Web")]
        public static void BuildWorld()
        {
            string previous = Environment.GetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB");
            try
            {
                Including = true;
                string folder = $"../artifacts/builds/web/{DateTime.Now:yyyyMMdd-HHmmss}-world-landscape-gm/FourBiomesWorld";
                Environment.SetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB", Path.GetFullPath(folder));
                AutumnFoothillsBuilder.BuildPlayerCityPreview();
            }
            finally
            {
                Including = false;
                Environment.SetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB", previous);
            }
        }

        [MenuItem("Sanguo/GM/Build Battle Web")]
        public static void BuildBattle()
        {
            try
            {
                Including = true;
                AutumnFoothillsBuilder.BuildLocalBattleWeb();
            }
            finally { Including = false; }
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!Including || report == null || scene.path != "Assets/Game/Scenes/FourBiomesWorld.unity") return;
            foreach (var root in scene.GetRootGameObjects())
            {
                var view = root.GetComponentInChildren<AutumnFoothillsCamera>();
                if (!view) continue;
                var manager = view.gameObject.AddComponent<GMManager>();
                manager.configTable = AssetDatabase.LoadAssetAtPath<TextAsset>(GMManager.ConfigPath);
                if (!manager.configTable) throw new BuildFailedException("GMConfig.json missing");
                manager.sandbox = true;
                return;
            }
            throw new BuildFailedException("GM camera missing");
        }
    }
}
