using NUnit.Framework;
using Sanguo.Presentation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class WorldHudLayoutTests
    {
        [TestCase(360, 640, 0, 0, 0, 0, 1f, 8f)]
        [TestCase(540, 960, 0, 0, 0, 0, 1.5f, 12f)]
        [TestCase(390, 844, 10, 10, 34, 44, 1.0277778f, 8.222222f)]
        [TestCase(414, 896, 16, 38, 21, 40, 1f, 8f)]
        [TestCase(390, 477, 12, 18, 17, 12, .9f, 43.2f)]
        public void BottomControlsStayInsideSafeAreaAndKeepGap(int width, int height,
            int left, int right, int bottom, int top, float scale, float gap)
        {
            var safe = new Rect(left, bottom, width - left - right, height - bottom - top);
            var hud = new WorldHudLayout(safe, height);
            var home = hud.CityButton(0);
            var move = hud.CityButton(1);
            var upgrade = hud.CityButton(2);
            var first = hud.TroopCard(0);
            var second = hud.TroopCard(1);

            Assert.LessOrEqual(hud.ManagementButton(3).xMax, safe.xMax);
            Assert.LessOrEqual(hud.BuildingCatalog.yMax, hud.ManagementButton(0).yMin);
            Assert.GreaterOrEqual(hud.BuildingCatalog.yMin, top);
            for (int i = 0; i < 10; i++)
            {
                var card = hud.BuildingCard(i);
                Assert.IsTrue(hud.BuildingCatalog.Contains(card.min) && hud.BuildingCatalog.Contains(card.max));
                for (int j = 0; j < i; j++) Assert.IsFalse(card.Overlaps(hud.BuildingCard(j)));
            }

            Assert.AreEqual(scale, hud.Scale, .0001f);
            Assert.AreEqual(left + 12 * scale, home.xMin, .001f);
            Assert.AreEqual(width - right - 14 * scale, second.xMax, .001f);
            Assert.AreEqual(94 * scale, move.width, .001f);
            Assert.AreEqual(62 * scale, first.width, .001f);
            Assert.AreEqual(8 * scale, move.xMin - home.xMax, .001f);
            Assert.AreEqual(8 * scale, upgrade.xMin - move.xMax, .001f);
            Assert.AreEqual(gap, first.xMin - move.xMax, .001f);
            Assert.AreEqual(6 * scale, second.xMin - first.xMax, .001f);
            Assert.IsFalse(move.Overlaps(first));
            foreach (var rect in new[] { home, move, upgrade, first, second })
            {
                Assert.GreaterOrEqual(rect.xMin, safe.xMin);
                Assert.LessOrEqual(rect.xMax, safe.xMax);
                Assert.GreaterOrEqual(rect.yMin, height - safe.yMax);
                Assert.AreEqual(height - bottom - 14 * scale, rect.yMax, .001f);
                Assert.AreEqual(46 * scale, rect.height, .001f);
            }
        }

        [Test]
        public void DiagonalOrderTipAvoidsEntireApproach()
        {
            var hud = new WorldHudLayout(new Rect(0, 0, 360, 640), 640);
            var start = new Vector2(20, 150);
            var end = new Vector2(200, 350);
            var tip = hud.OrderTip(end, start, System.Array.Empty<Rect>());
            for (int i = 0; i <= 100; i++)
                Assert.IsFalse(tip.Contains(Vector2.Lerp(start, end, i / 100f)));
        }

        [Test]
        public void AttackTipClearsEnemyBadgeAndLanding()
        {
            var hud = new WorldHudLayout(new Rect(0, 0, 540, 960), 960);
            var end = new Vector2(82, 735);
            var badge = new Rect(58, 676, 49, 30);
            var tip = hud.OrderTip(end, new Vector2(166, 619), new[] { badge });
            Assert.IsFalse(tip.Overlaps(badge));
            Assert.IsFalse(tip.Overlaps(new Rect(67, 720, 30, 30)));
            Assert.That(tip.yMax, Is.LessThan(hud.CityButton(0).yMin));
        }

        [TestCase(16, 44)]
        [TestCase(352, 44)]
        [TestCase(16, 805)]
        [TestCase(352, 805)]
        public void OrderTipAvoidsPointerCutoutsAndBottomControls(float x, float y)
        {
            var hud = new WorldHudLayout(new Rect(16, 34, 336, 766), 844);
            var tip = hud.OrderTip(new Vector2(x, y), new Vector2(180, 610), System.Array.Empty<Rect>());
            Assert.That(tip.xMin, Is.GreaterThanOrEqualTo(16));
            Assert.That(tip.xMax, Is.LessThanOrEqualTo(352));
            Assert.That(tip.yMin, Is.GreaterThanOrEqualTo(44));
            Assert.That(tip.yMax, Is.LessThan(hud.CityButton(0).yMin));
            Assert.IsFalse(tip.Overlaps(new Rect(x - 8, y - 8, 16, 16)));
        }

        [Test]
        public void InsetScreenSeparatesRelocationAndFirstCardHits()
        {
            var hud = new WorldHudLayout(new Rect(10, 34, 370, 766), 844);
            var move = hud.CityButton(1);
            var first = hud.TroopCard(0);
            // At 390 x 844, x = 233 used to activate both controls.
            var moveEdge = new Vector2(223, 772);
            var gap = new Vector2(228, 772);
            var cardEdge = new Vector2(233, 772);
            Assert.IsTrue(move.Contains(moveEdge));
            Assert.IsFalse(first.Contains(moveEdge));
            Assert.IsFalse(move.Contains(gap));
            Assert.IsFalse(first.Contains(gap));
            Assert.IsFalse(move.Contains(cardEdge));
            Assert.IsTrue(first.Contains(cardEdge));
        }
    }
}
