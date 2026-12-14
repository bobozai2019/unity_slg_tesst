using System;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;
using Building = Sanguo.Data.PlayerCityLayout.Building;

namespace Sanguo.Tests
{
    public class PlayerCityLayoutTests
    {
        [Test]
        public void HalfOpenEdgesSelfAndDefenses()
        {
            var layout = new PlayerCityLayout { buildings = new[]
            {
                new Building { id = 1, size = 9, x = -5, z = 5 },
                new Building { id = 2, size = 0 },
                new Building { id = 3, size = 3, x = -1, z = -1 }
            }};
            var b = layout.buildings[2];
            Assert.IsTrue(layout.CanMove(b));
            b.z = 2;
            Assert.IsTrue(layout.CanMove(b));
            b.z++;
            Assert.IsFalse(layout.CanMove(b));
            b.x = 18;
            Assert.IsTrue(layout.CanMove(b));
            b.x++;
            Assert.IsFalse(layout.CanMove(b));
            b.x = -21;
            Assert.IsFalse(layout.CanMove(b));
            Assert.Less(Vector3.Distance(layout.buildings[0].Center, new Vector3(-.1f,.01f,.9f)), .0001f);
        }

        [Test]
        public void PointRejectsWaterAndOutOfBoundsButAllowsAdjacentShore()
        {
            var heights = new byte[528 * 960];
            Array.Fill(heights, (byte)23);
            Assert.IsTrue(PlayerCityLayout.TrySite(heights, Vector3.zero, out var p));
            Assert.AreEqual(new Vector3(1,.4f,1), p);
            Assert.IsFalse(PlayerCityLayout.TrySite(heights, new Vector3(-199,0,0), out _));
            int edge = 240 * 528 + 99 + 1;
            heights[edge] = 0;
            Assert.IsTrue(PlayerCityLayout.TrySite(heights, p, out _));
            heights[edge - 1] = 0;
            Assert.IsFalse(PlayerCityLayout.TrySite(heights, p, out _));
            heights[edge - 1] = 23;
            heights[edge] = 33;
            Assert.IsTrue(PlayerCityLayout.TrySite(heights, p, out _));
            heights = null;
            Assert.IsFalse(PlayerCityLayout.TrySite(heights, p, out _));
        }
    }
}
