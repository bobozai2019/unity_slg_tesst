using NUnit.Framework;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class RegimentTrafficGeometryTests
    {
        [TestCase(.7f, false)]
        [TestCase(.5f, true)]
        public void HeightAndHorizontalClearanceMustOverlapAtTheSameParameters(float height, bool expected)
        {
            var a = new RegimentRouteLease.Piece { from = Vector3.zero, to = new Vector3(0, .25f, .25f), surface = "slope" };
            var b = new RegimentRouteLease.Piece { from = new Vector3(1.004f, -.01f, height), to = new Vector3(1.004f, -.01f, height), surface = "flat" };
            Assert.That(RegimentRouteLease.Intersects(a, b), Is.EqualTo(expected));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ProjectedCrossingConflictsOnlyWhereTheHeightsAreClose(bool meetAtCrossing)
        {
            var a = new RegimentRouteLease.Piece { from = Vector3.zero, to = Vector3.right, surface = "flat" };
            var b = new RegimentRouteLease.Piece { from = new Vector3(.5f, -2, meetAtCrossing ? -2 : 0), to = new Vector3(.5f, 2, meetAtCrossing ? 2 : 4), surface = "slope" };
            Assert.That(RegimentRouteLease.Intersects(a, b), Is.EqualTo(meetAtCrossing));
        }
        [Test]
        public void SameSurfaceRetainsThePhysicalBodyHorizontalClearanceRule()
        {
            var a = new RegimentRouteLease.Piece { from = Vector3.zero, to = Vector3.right, surface = "same" };
            var b = new RegimentRouteLease.Piece { from = new Vector3(.5f, .5f, 100), to = new Vector3(.5f, .5f, 100), surface = "same" };
            Assert.That(RegimentRouteLease.Intersects(a, b), Is.True);
        }
    }
}
