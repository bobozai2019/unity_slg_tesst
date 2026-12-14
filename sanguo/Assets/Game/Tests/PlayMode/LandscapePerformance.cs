#if UNITY_EDITOR_WIN
using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    // A single CLI filter runs the six independent fixtures without another
    // domain reload, polling during samples or sharing storage between runs.
    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit("Foreground landscape"), Order(1)]
        public IEnumerator LandscapePerfTourA() => Sample("tour");

        [UnityTest, Explicit("Foreground landscape"), Order(2)]
        public IEnumerator LandscapePerfTourB() => Sample("tour");

        [UnityTest, Explicit("Foreground landscape"), Order(3)]
        public IEnumerator LandscapePerfMemoryA() => Sample("tour",true);

        [UnityTest, Explicit("Foreground landscape"), Order(4)]
        public IEnumerator LandscapePerfMemoryB() => Sample("tour",true);

        [UnityTest, Explicit("Foreground landscape"), Order(5)]
        public IEnumerator LandscapePerfMarchA() => Crossing(true,false);

        [UnityTest, Explicit("Foreground landscape"), Order(6)]
        public IEnumerator LandscapePerfMarchB() => Crossing(true,false);
    }
}
#endif
