using NUnit.Framework;
using UnityEditor;

namespace Sanguo.Tests
{
    public sealed class MainSceneTests
    {
        [Test]
        public void FourBiomesWorldIsTheOnlyBuildScene()
        {
            var scenes = EditorBuildSettings.scenes;
            Assert.That(scenes, Has.Length.EqualTo(1));
            var main = scenes[0];
            Assert.IsTrue(main.enabled);
            Assert.AreEqual("Assets/Game/Scenes/FourBiomesWorld.unity", main.path);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(main.path));
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(main.path), main.guid.ToString());
        }
    }
}
