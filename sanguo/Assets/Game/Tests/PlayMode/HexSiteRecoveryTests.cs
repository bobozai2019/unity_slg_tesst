#if UNITY_EDITOR_WIN
using System.Collections;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexSiteRecoveryTests : IsolatedCityFixture
    {
        [UnityTest]
        public IEnumerator LegacyInsideCourt() => Recover(false,495);

        [UnityTest]
        public IEnumerator CommittedInsideCourt() => Recover(true,497);

        private IEnumerator Recover(bool committed,int z)
        {
            var initial=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Shared/PlayerCity/Initial.json");
            var source=JsonUtility.FromJson<PlayerCityLayout>(initial.text);
            var storage=CityStorage.Current;
            if(committed)
            {
                var rules=new HexHomeLayout(source);
                var store=new CitySaveStore(storage,rules);
                var save=new CitySave
                {
                    layout=rules.ConvertLegacy(source,out _,out _),
                    point=new PlayerWorldPoint { cityId="player",anchorXZ=new Vector2(343,z) }
                };
                Assert.AreEqual(CityError.None,store.Publish(save,0,"legacy-site",out _));
            }
            else
            {
                source.worldX=343;
                source.worldZ=z;
                storage.SetString(CitySaveStore.Legacy,JsonUtility.ToJson(source));
            }
            string before=storage.GetString(CitySaveStore.Legacy);
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity",new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var city=Object.FindAnyObjectByType<PlayerCity>();
            var troops=city.GetComponent<WorldTroops>();
            Assert.IsFalse(city.CanDeploy);
            Assert.IsNull(troops.Session);
            string layout=JsonUtility.ToJson(city.LayoutSnapshot);
            city.BeginRelocation();
            city.PreviewSite(new Vector3(327,0,477));
            Assert.IsTrue(city.Valid);
            city.Cancel();
            Assert.IsFalse(city.CanDeploy);
            Assert.IsNull(troops.Session);
            Assert.AreEqual(before,storage.GetString(CitySaveStore.Legacy));
            city.BeginRelocation();
            city.PreviewSite(new Vector3(343,0,z));
            Assert.IsFalse(city.Valid);
            city.PreviewSite(new Vector3(327,0,477));
            city.Confirm();
            yield return null;
            Assert.IsTrue(city.CanDeploy,troops.LastDeploymentError);
            Assert.AreEqual(1,troops.DeploymentCount);
            Assert.AreEqual(layout,JsonUtility.ToJson(city.LayoutSnapshot));
            Assert.AreEqual(327,city.Position.x);
            Assert.AreEqual(7,troops.Session.units.Length);
        }
    }
}
#endif
