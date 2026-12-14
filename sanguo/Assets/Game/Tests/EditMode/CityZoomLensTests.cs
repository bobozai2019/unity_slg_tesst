using NUnit.Framework;
using Sanguo.Streaming;
using UnityEngine;

namespace Sanguo.Tests
{
    public class CityZoomLensTests
    {
        [Test]
        public void DisplayIsContinuousAndInvertibleAcrossLensChanges()
        {
            foreach (float boundary in new[] { CityZoomLens.Rest, CityZoomLens.Home, CityZoomLens.Inside, CityZoomLens.Exit, CityZoomLens.Tactical, 3000 })
            {
                float before = CityZoomLens.Size(boundary - .01f);
                float at = CityZoomLens.Size(boundary);
                float after = CityZoomLens.Size(boundary + .01f);
                Assert.Less(before, at);
                Assert.Greater(after, at);
                Assert.Less(after - before, .001f);
            }
            float last = 0;
            for (float dxf = CityZoomLens.DetailHard; dxf < CityZoomLens.Tactical + 20; dxf += .1f)
            {
                float size = CityZoomLens.Size(dxf);
                Assert.Greater(size, last);
                Assert.AreEqual(dxf, CityZoomLens.FromSize(size), .001f);
                last = size;
            }
        }

        [TestCase(30, 1f)]
        [TestCase(60, 1f)]
        [TestCase(30, .5f)]
        [TestCase(60, .5f)]
        public void ElasticZoneReturnsWithoutOvershoot(int fps, float depth)
        {
            float value = Mathf.Lerp(CityZoomLens.Rest, CityZoomLens.Hard, depth);
            float target = CityZoomLens.Gesture(value, .99f);
            Assert.AreEqual(value * (1 - .01f * (1 - depth) * (1 - depth)), target, .0001f);
            int frames = 0;
            while (value < CityZoomLens.Rest && frames < fps)
            {
                value = CityZoomLens.Rebound(value, 1f / fps);
                frames++;
            }
            Assert.AreEqual(CityZoomLens.Rest, value);
            Assert.AreEqual(.5f * depth * fps, frames, 1);
        }

        [Test]
        public void FlightTiming()
        {
            Assert.Zero(CityZoomLens.FlightProgress(.4f, true));
            Assert.AreEqual(.35714286f, CityZoomLens.FlightProgress(.5f, true), .00001f);
            Assert.AreEqual(.35714286f, CityZoomLens.FlightProgress(.15f, false), .00001f);
            Assert.AreEqual(1, CityZoomLens.FlightProgress(.6f, true));
            Assert.AreEqual(1, CityZoomLens.FlightProgress(.3f, false));
        }
    }
}
