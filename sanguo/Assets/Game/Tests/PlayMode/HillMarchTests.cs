#if UNITY_EDITOR_WIN
using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class InvalidCityMapTests : IsolatedCityFixture
    {
        protected override bool ExpectStorageReads => false;

        [UnityTest]
        public IEnumerator StaleMapIsReportedOnceBeforeOpeningStorage()
        {
            PrebakedNavigationCatalog copy = null;
            void BreakCopy(Scene scene,LoadSceneMode mode)
            {
                var player = Object.FindAnyObjectByType<PlayerCity>();
                copy = Object.Instantiate(player.navigation);
                copy.sourceHash = "stale";
                player.navigation = copy;
            }
            LogAssert.Expect(LogType.Exception,new Regex("InvalidOperationException: STALE_NAV"));
            SceneManager.sceneLoaded += BreakCopy;
            try
            {
                yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    "Assets/Game/Scenes/FourBiomesWorld.unity",new LoadSceneParameters(LoadSceneMode.Single));
                for (int i=0;i<300;i++) yield return null;
                var player = Object.FindAnyObjectByType<PlayerCity>();
                Assert.IsTrue(player.WorldUnavailable);
                Assert.IsFalse(player.CanDeploy);
                Assert.IsNull(player.GetComponent<WorldTroops>().Session);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                SceneManager.sceneLoaded -= BreakCopy;
                if (copy) Object.Destroy(copy);
            }
        }
    }

    public sealed class HillMarchTests : LoadedCityFixture
    {
        private void Relocate(int x, int z)
        {
            var guard = troops.Session.units[6].position;
            int count = troops.DeploymentCount;
            city.BeginRelocation();
            city.PreviewSite(new Vector3(x,0,z));
            Assert.IsTrue(city.Valid,$"Invalid {x},{z}");
            city.Confirm();
            Assert.AreEqual(count+1,troops.DeploymentCount,troops.LastDeploymentError);
            Assert.AreEqual(guard,troops.Session.units[6].position);
            var grid = troops.Arena.grid;
            Assert.AreEqual(grid.Elevation(x-grid.Origin.x,z-grid.Origin.y)+.1f,city.Position.y,.001f);
        }

        private IEnumerator WaitForView()
        {
            double timeout = Now+18;
            yield return null;
            while (!world.ViewReady && Now<timeout) yield return null;
            Assert.IsTrue(world.ViewReady);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RelocationKeepsGuardsAndSouthEdgeCityIsEditable()
        {
            Relocate(325,509);
            Relocate(319,509);
            Relocate(565,989);
            Relocate(333,-467);
            int count = troops.DeploymentCount;
            city.ReturnHome();
            yield return WaitForView();
            Assert.IsTrue(city.Inside);
            world.ResumeMapFocus();
            view.transform.position = world.LimitMotion(view.transform.position+Vector3.right*.15f);
            yield return null;
            Assert.IsTrue(city.Inside);
            Assert.IsTrue(city.PreviewUpgrade(false));
            city.Confirm();
            Assert.AreEqual(count,troops.DeploymentCount);
            yield return CaptureGameView("hills","south");
            yield return Load();
            Assert.AreEqual(-467,city.Position.z);
            city.ReturnHome();
            yield return WaitForView();
            Assert.IsTrue(city.Inside);
        }

        [UnityTest]
        public IEnumerator CheckAllPassesAndObliquePicking()
        {
            var grid = troops.Arena.grid;
            var nav = troops.Session.nav;
            Assert.Greater(grid.Roads.Count,700);
            int tested = 0;
            foreach (var road in grid.Roads)
            {
                Vector3 a = road.Foot-grid.Origin, b = road.Crest-grid.Origin;
                Assert.Greater(troops.WorldPoint(b).y-troops.WorldPoint(a).y,1.2f);
                Assert.IsTrue(nav.CanSweep("ground",a,b),road.Foot.ToString());
                Assert.AreEqual(PathStatus.Success,nav.FindPath(a,"ground",b,"ground","infantry",nav.NavRevision).status,road.Foot.ToString());
                Assert.AreEqual(PathStatus.Success,nav.FindPath(b,"ground",a,"ground","infantry",nav.NavRevision).status,road.Crest.ToString());
                if (++tested%60 == 0) yield return null;
            }
            var ray = new Ray(new Vector3(512,50,-12.7f),new Vector3(0,-1,1).normalized);
            Assert.IsTrue(HexPointer.Resolve(ray,troops.Arena,nav,out var target,out _));
            Assert.AreEqual(28,target.UVH.y+grid.Origin.y,.2f);
            var grazing = new Ray(new Vector3(517,50,-11.92f),new Vector3(0,-1,1).normalized);
            Assert.IsFalse(HexPointer.Resolve(grazing,troops.Arena,nav,out var cliff,out _));
            Assert.AreEqual(30.78f,cliff.UVH.y+grid.Origin.y,.2f);
            var copy = Object.Instantiate(city.navigation);
            try
            {
                copy.regions[0].firstData = copy.data.Count;
                Assert.Throws<System.InvalidOperationException>(()=>copy.Validate(nav.Map,.5f,"land"));
            }
            finally { Object.Destroy(copy); }
            Debug.Log($"Hill roads checked in both directions: {tested}");
        }

        private void March(Vector2 worldPoint)
        {
            var session = troops.Session;
            var unit = session.units[0];
            Vector2 destination = worldPoint-troops.Arena.grid.Origin;
            Assert.IsTrue(session.Order(0,destination,"ground"),unit.motor.LastReason);
            for (int i=0;i<650 && !unit.motor.Arrived;i++) session.Step();
            Assert.Less(Vector2.Distance(unit.position,destination),.05f,
                $"{worldPoint} {unit.position} {unit.motor.LastReason}");
        }

        [UnityTest]
        public IEnumerator MarchPastTheOldCrestToTheUpperPlateauAndReturn()
        {
            var foot = new Vector2(544,506);
            var summit = new Vector2(542,528);
            Relocate(549,517);
            March(foot);
            March(summit);
            Assert.IsTrue(troops.Session.Stop(0,troops.Session.Epoch));
            March(foot);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FourBiomesClimbParkAndReturn()
        {
            var grid = troops.Arena.grid;
            foreach (var foot in new[] {new Vector2(704,562),new Vector2(244,612),
                                         new Vector2(510,232),new Vector2(220,124)})
            {
                var road = grid.Roads.Single(r=>r.Foot==foot);
                Relocate((int)foot.x+5,(int)foot.y+11);
                var nav = troops.Session.nav;
                Vector2 a = foot-grid.Origin, b = road.Crest-grid.Origin;
                Vector2 side = Vector2.Perpendicular((b-a).normalized);
                bool cliff = false;
                for (int k=-12;k<=12;k+=2)
                    if (!nav.CanSweep("ground",a+k*side,b+k*side)) cliff=true;
                Assert.IsTrue(cliff);
                March(foot);
                March(road.Crest);
                Assert.IsTrue(troops.Session.Stop(0,troops.Session.Epoch));
                world.FlyTo(troops.WorldPoint((a+b)*.5f),18,BiomeWorldStreaming.FocusTarget.SystemCity);
                yield return WaitForView();
                var screen = view.WorldToScreenPoint(troops.WorldPoint(b));
                Assert.IsTrue(HexPointer.Resolve(view.ScreenPointToRay(screen),troops.Arena,nav,out var target,out _),foot.ToString());
                Assert.Less(Vector2.Distance(target.UVH,b),.2f);
                yield return CaptureGameView("hills","pass-"+foot.x);
                March(foot);
            }
        }
    }
}
#endif
