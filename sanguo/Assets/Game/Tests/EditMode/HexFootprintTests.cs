using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexFootprintTests
    {
        [Test]
        public void SixNeighborsAndRotationsAreStableAcrossSeams()
        {
            foreach (var anchor in new[] { default(HexCoord), new HexCoord(-1, 0), new HexCoord(132, -132) })
            {
                var neighbors = Enumerable.Range(0, 6).Select(anchor.Neighbor).Distinct().ToArray();
                Assert.AreEqual(6, neighbors.Length);
                Assert.IsTrue(neighbors.All(c => c.Distance(anchor) == 1));
                foreach (var offsets in new[] { new HexCoord().Disk(0).ToArray(), new HexCoord().Disk(1).ToArray(),
                    new[] { new HexCoord(), new HexCoord(-1, 0), new HexCoord(0, 2) } })
                {
                    var rotated = offsets;
                    for (int i = 0; i < 6; i++)
                    {
                        var footprint = new HexFootprint("test", offsets, i);
                        CollectionAssert.AreEquivalent(rotated.Select(c => c + anchor), footprint.At(anchor));
                        rotated = rotated.Select(c => c.Rotate(1)).ToArray();
                    }
                    CollectionAssert.AreEqual(offsets, rotated);
                }
            }
        }
    }
}
