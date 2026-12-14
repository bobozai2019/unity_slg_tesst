#if UNITY_EDITOR
using System.Collections;
using System.IO;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexHomeVisualTests : IsolatedCityFixture
    {
        [UnityTest]
        public IEnumerator PreviewCancelConfirmAndDuplicatePreserveBuildingsAndNavigation()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var city = Object.FindAnyObjectByType<PlayerCity>();
            var world = city.GetComponent<BiomeWorldStreaming>();
            var field = city.GetComponent<WorldTroops>();
            var view = city.GetComponent<Camera>();
            view.aspect = 9f / 16;
            var session = field.Session;
            int revision = session.nav.NavRevision;
            city.ReturnHome();
            double timeout = Time.realtimeSinceStartupAsDouble + 10;
            while (world.InFlight && Time.realtimeSinceStartupAsDouble < timeout) yield return null;
            yield return null;
            Assert.IsTrue(city.Inside);
            var root = GameObject.Find("Player City 1").transform;
            var hall = root.Find("Building 5 type 1");
            var scale = hall.localScale;
            var mesh = root.Find("Fortifications/Perimeter").GetComponent<MeshFilter>().sharedMesh;
            var before = mesh.bounds;
            Assert.IsEmpty(root.GetComponentsInChildren<Collider>(true));
            yield return CaptureGameView("upgrade", "before");
            Assert.IsTrue(city.PreviewUpgrade(false));
            Assert.Greater(mesh.bounds.size.x, before.size.x);
            Assert.AreEqual(8, city.LayoutSnapshot.innerRadius);
            yield return null;
            yield return CaptureGameView("upgrade", "preview");
            city.Cancel();
            Assert.AreEqual(before, mesh.bounds);
            Assert.IsTrue(city.PreviewUpgrade(false));
            InterruptNextWrite();
            city.Confirm();
            Assert.AreEqual(before, mesh.bounds);
            Assert.AreEqual(8, city.LayoutSnapshot.innerRadius);
            Assert.Zero(city.LayoutSnapshot.layoutRevision);
            Assert.IsTrue(city.PreviewUpgrade(false));
            city.Confirm();
            city.Confirm();
            yield return null;
            Assert.AreEqual(10, city.LayoutSnapshot.innerRadius);
            Assert.AreEqual(1, city.LayoutSnapshot.layoutRevision);
            yield return CaptureGameView("upgrade", "confirmed");
            Assert.IsTrue(city.PreviewUpgrade(true));
            city.Confirm();
            yield return null;
            Assert.AreEqual(3, city.LayoutSnapshot.wallRings);
            Assert.AreEqual(10, city.LayoutSnapshot.innerRadius);
            Assert.AreEqual(scale, hall.localScale);
            Assert.AreSame(session, field.Session);
            Assert.AreEqual(revision, session.nav.NavRevision);
            Assert.IsFalse(city.PreviewUpgrade(true));
            Assert.IsTrue(city.PreviewUpgrade(false));
            city.Confirm();
            yield return null;
            Assert.AreEqual(12, city.LayoutSnapshot.innerRadius);
            Assert.AreEqual(scale, hall.localScale);
            foreach (var vertex in mesh.vertices)
            {
                var screen = view.WorldToViewportPoint(root.TransformPoint(vertex));
                Assert.That(screen.x, Is.InRange(.01f, .99f));
                Assert.That(screen.y, Is.InRange(.16f, .99f));
            }
            yield return CaptureGameView("upgrade", "maximum");
        }
    }
}
#endif
