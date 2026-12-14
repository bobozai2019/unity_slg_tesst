using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public sealed class RegimentWideRouteTests
    {
        [TestCase("open", true)]
        [TestCase("rock", false)]
        [TestCase("water", false)]
        [TestCase("edge", false)]
        public void PassingCertificateCoversBothSideLanesAndRejectsInsufficientMargins(string layout, bool expected)
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "passing-certificate-" + layout;
            MapEditing.AddChunk(source, Vector2Int.zero);
            if (layout == "rock")
                MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(8, 8.9f), new Vector2(.3f, .3f), 0);
            if (layout == "water")
                MapEditing.Paint(source, new Vector2Int(8, 9), TerrainKind.Water, null);
            var map = MapCompiler.Build(source);
            try
            {
                Assert.That(map.validationIssues, Is.Empty);
                var nav = new SurfaceNavigator(map);
                var from = layout == "edge" ? new Vector2(.75f, 3) : new Vector2(3, 8);
                var to = layout == "edge" ? new Vector2(.75f, 13) : new Vector2(13, 8);
                var body = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
                var passing = new NavigationAgentProfile { profileId = "infantry", radius = 1.01f };
                Assert.That(nav.Domain.CanSweep("ground", from, to, body), Is.True);
                bool certified = nav.Domain.CanSweepWithinSurface("ground", from, to, passing);
                Assert.That(certified, Is.EqualTo(expected));
                if (certified)
                {
                    var direction = (to - from).normalized;
                    var side = new Vector2(-direction.y, direction.x);
                    for (int i = 0; i <= 40; i++)
                    {
                        var point = Vector2.Lerp(from, to, i / 40f);
                        Assert.That(nav.Domain.CanSweep("ground", point, point + side * .505f, body), Is.True);
                        Assert.That(nav.Domain.CanSweep("ground", point, point - side * .505f, body), Is.True);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(map);
                Object.DestroyImmediate(source);
            }
        }
    }
}
