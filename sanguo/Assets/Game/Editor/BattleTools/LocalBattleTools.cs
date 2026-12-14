using System;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Sanguo.Editor
{
    [InitializeOnLoad]
    public sealed class LocalBattleTools : IProcessSceneWithReport
    {
        private const string ScenePath = "Assets/Game/Scenes/FourBiomesWorld.unity";
        private const string Pending = "Sanguo.LocalBattle.Pending";
        internal static bool TestBuild, MobileStress;
        public int callbackOrder => 0;

        static LocalBattleTools()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Pending, false))
                    Attach(SceneManager.GetActiveScene());
                if (state == PlayModeStateChange.EnteredEditMode)
                    SessionState.EraseBool(Pending);
            };
        }

        [MenuItem("Sanguo/Battle/Local Battle Test")]
        public static void Launch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(ScenePath);
            }
            SessionState.SetBool(Pending, true);
            EditorApplication.EnterPlaymode();
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (TestBuild && report != null && scene.path == ScenePath) Attach(scene);
        }

        private static void Attach(Scene scene)
        {
            if (scene.path != ScenePath) throw new InvalidOperationException("Expected FourBiomesWorld");
            foreach (var root in scene.GetRootGameObjects())
            {
                var world = root.GetComponentInChildren<BiomeWorldStreaming>();
                if (!world) continue;
                var run = world.gameObject.AddComponent<LocalBattleBootstrap>();
                const string folder = "Assets/Game/Content/Shared/LocalBattle/";
                if (MobileStress)
                {
                    run.mobileStress = true;
                    run.config = Sanguo.Data.LocalBattleConfig.Minimum();
                    run.archerAtlas = AssetDatabase.LoadAssetAtPath<UnityEngine.Texture2D>(folder + "LocalArchers.png");
                    run.archerFrames = AssetDatabase.LoadAssetAtPath<UnityEngine.TextAsset>(folder + "LocalArchersFrames.json");
                    run.volleyShader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(folder + "LocalVolley.shader");
                    if (!run.volleyShader || !run.volleyShader.isSupported)
                        throw new InvalidOperationException("Missing or unsupported volley shader");
                    if (!run.archerAtlas || !run.archerFrames)
                        throw new InvalidOperationException("Missing local archer atlas or frame data");
                }
                run.atlas = AssetDatabase.LoadAssetAtPath<UnityEngine.Texture2D>(folder + "LocalArms.png");
                run.frames = AssetDatabase.LoadAssetAtPath<UnityEngine.TextAsset>(folder + "LocalArmsFrames.json");
                run.shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(folder + "LocalArms.shader");
                run.instancedTemplate = AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(folder + "LocalArms.mat");
                run.arenaFile = AssetDatabase.LoadAssetAtPath<UnityEngine.TextAsset>(AutumnFoothillsBuilder.BattleArenaPath);
                run.expectedTerrain = AutumnFoothillsBuilder.BattleTerrainHash();
                run.mapHash = AssetDatabase.GetAssetDependencyHash(ScenePath).ToString();
                run.artHash = AssetDatabase.GetAssetDependencyHash("Assets/Game/Content/Shared/LocalBattle/LocalArms.png").ToString();
                if (MobileStress)
                    run.artHash += AssetDatabase.GetAssetDependencyHash(folder + "LocalArchers.png").ToString()
                        + AssetDatabase.GetAssetDependencyHash(folder + "LocalArchersFrames.json").ToString()
                        + AssetDatabase.GetAssetDependencyHash(folder + "LocalVolley.shader").ToString();
                return;
            }
            throw new InvalidOperationException("Missing biome camera");
        }
    }
}
