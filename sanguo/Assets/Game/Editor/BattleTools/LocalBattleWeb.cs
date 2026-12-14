using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        [MenuItem("Sanguo/Battle/Build Local Battle Web")]
        public static void BuildLocalBattleWeb() => BuildBattleWeb(false);

        [MenuItem("Sanguo/Battle/Build Mobile Stress Web")]
        public static void BuildMobileStressWeb() => BuildBattleWeb(true);

        private static void BuildBattleWeb(bool mobile)
        {
            const string art = "Assets/Game/Content/Shared/LocalBattle/LocalArms";
            if (!AssetDatabase.LoadAssetAtPath<Material>(art + ".mat"))
            {
                var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(art + ".shader"))
                {
                    enableInstancing = true,
                    mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(art + ".png")
                };
                AssetDatabase.CreateAsset(material, art + ".mat");
                AssetDatabase.SaveAssets();
            }
            string source = Environment.GetEnvironmentVariable("LOCAL_BATTLE_BUNDLES");
            if (mobile && !File.ReadAllText(BattleArenaPath).Contains(BattleTerrainHash()))
                BakeLocalArena();
            string suffix = mobile ? "-mobile-stress" : GMBuild.Including ? "-local-battle-gm" : "-local-battle";
            string output = Path.GetFullPath("../artifacts/builds/web/" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + suffix);
            Debug.Log("Local battle web output " + output);
            try
            {
                LocalBattleTools.MobileStress = mobile;
                LocalBattleTools.TestBuild = true;
                BuildSavedWorldWeb(output, source);
                string index = Path.Combine(output, "index.html");
                const string portrait = @"<style>
                    body { margin:0; background:#102123; overflow:hidden }
                    #unity-container.unity-desktop, #unity-container.unity-mobile {
                        position:fixed; inset:0; transform:none; display:grid; place-items:center
                    }
                    #unity-canvas { width:min(100vw,56.25vh)!important; height:min(100vh,177.77778vw)!important; touch-action:none }
                    #unity-footer { display:none }
                    </style>";
                var html = File.ReadAllText(index).Replace("</head>", portrait + "</head>");
                if (mobile)
                    html = html.Replace("createUnityInstance(canvas, config,", "createUnityInstance(canvas, Object.assign(config, {devicePixelRatio:1}),")
                        .Replace("56.25vh", "56.25dvh").Replace("100vh,177", "100dvh,177");
                File.WriteAllText(index, html);
                Debug.Log("Battle Web ready " + output);
            }
            finally
            {
                LocalBattleTools.TestBuild = LocalBattleTools.MobileStress = false;
            }
        }
    }
}
