using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexGridTests
    {
        [TestCase(8, 217)]
        [TestCase(10, 331)]
        [TestCase(12, 469)]
        public void UniqueDiskAndRing(int radius, int count)
        {
            var center = new HexCoord(-132, 64);
            var disk = center.Disk(radius).Distinct().ToArray();
            Assert.AreEqual(count, disk.Length);
            Assert.AreEqual(6 * radius, disk.Count(c => c.Distance(center) == radius));
            foreach (var cell in disk)
            {
                Assert.LessOrEqual(cell.Distance(center), radius);
                Assert.AreEqual(cell, GridSpec.World.Resolve(GridSpec.World.Center(cell)));
            }
        }

        [Test]
        public void EdgeTieRepairsQThenRThenS()
        {
            var grid = GridSpec.World;
            Assert.AreEqual(new HexCoord(1, 0), grid.Resolve(new Vector2(.5f, 0)));
            Assert.AreEqual(new HexCoord(-1, 0), grid.Resolve(new Vector2(-.5f, 0)));
            Assert.AreEqual(new HexCoord(), grid.Resolve(new Vector2(.4999f, 0)));
            Assert.AreEqual(new HexCoord(), grid.Resolve(new Vector2(-.4999f, 0)));
            Assert.AreEqual(new HexCoord(1, 0), grid.Resolve(new Vector2(.5f, Mathf.Sqrt(3) / 6)));
            Assert.AreEqual(new HexCoord(-1, 0), grid.Resolve(new Vector2(-.5f, -Mathf.Sqrt(3) / 6)));
            Assert.AreEqual(new HexCoord(0, 1), grid.Resolve(new Vector2(.25f, .43301272f)));
            Assert.AreEqual(new HexCoord(0, -1), grid.Resolve(new Vector2(-.25f, -.43301272f)));
            Assert.Throws<ArgumentException>(() => grid.Resolve(new Vector2(float.NaN, 0)));
        }

        [Test]
        public void WorldAndLocalStaySeparateWhenCityMoves()
        {
            var site = new Vector2(343, 496.05f);
            var original = GridSpec.WorldAt(site);
            var local = GridSpec.Local("one", new Vector2(-3, 4), .2f, 1);
            var cell = new HexCoord(3, -2);
            Assert.AreEqual(cell, local.LocalAt(local.Center(cell)).cell);
            Assert.AreNotEqual(local.SpaceId, GridSpec.World.SpaceId);
            Assert.AreNotEqual(typeof(LocalHex), typeof(WorldHex));
            Assert.Throws<InvalidOperationException>(() => GridSpec.World.LocalAt(site));
            foreach (int x in new[] { 327, 319, -197 })
            {
                var origin = new Vector2(x - 32, 445);
                var point = new Vector3(site.x, 4, site.y);
                var uvh = GridSpec.ToLocalUVH(point, origin);
                Assert.AreEqual(4, uvh.z);
                Assert.AreEqual(point, GridSpec.ToWorld(uvh, origin));
                Assert.AreEqual(original, GridSpec.WorldAt(site));
            }
        }

        [Test]
        public void InvalidTemplatesAndSpacingFailBeforeUse()
        {
            Assert.Throws<ArgumentException>(() => GridSpec.Local("one", Vector2.zero, 0, 0));
            Assert.Throws<ArgumentException>(() => GridSpec.Local("one", Vector2.zero, float.PositiveInfinity, 0));
            Assert.Throws<ArgumentException>(() => new HexFootprint("a", Array.Empty<HexCoord>(), 0));
            Assert.Throws<ArgumentException>(() => new HexFootprint("a", new HexCoord[2], 0));
            Assert.Throws<ArgumentException>(() => new HexFootprint("a", new HexCoord[1], 6));
        }
    }
}
