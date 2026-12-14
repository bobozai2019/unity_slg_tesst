using UnityEngine;

namespace Sanguo.Streaming
{
    public static class CityZoomLens
    {
        public const float DetailHard = 30f;
        public const float DetailRest = 34f;
        public const float Hard = 80f;
        public const float Rest = 86f;
        public const float Home = 160f;
        public const float Inside = 260f;
        public const float Exit = 285f;
        public const float Tactical = 1600f;
        public const float Maximum = 72000f;

        // Use forty zoom units per world unit of orthographic half-height.
        public static float Size(float zoom) => Mathf.Clamp(zoom, DetailHard, Maximum) / 40f;

        public static float FromSize(float size) => Mathf.Clamp(size * 40f, DetailHard, Maximum);

        // Keep depth correction gentle near the city and scale it with the visible map.
        public static float BillboardDistance(float size) => 48f + 2.5f * size;

        public static float Gesture(float current, float ratio, bool detail = false)
        {
            float hard = detail ? DetailHard : Hard;
            float weight = Mathf.InverseLerp(hard, detail ? DetailRest : Rest, current);
            return Mathf.Clamp(current * (ratio < 1 ? Mathf.Lerp(1, ratio, weight * weight) : ratio), hard, Maximum);
        }

        public static float Rebound(float current, float seconds, bool detail = false)
        {
            float rest = detail ? DetailRest : Rest;
            return Mathf.MoveTowards(current, rest, (rest - (detail ? DetailHard : Hard)) * seconds / .5f);
        }

        public static float FlightProgress(float seconds, bool entering)
        {
            float t = Mathf.Clamp01(entering ? (seconds - .4f) / .2f : seconds / .3f);
            return t < .7f ? t * t / .7f : .7f + .3f * Mathf.Sqrt((t - .7f) / .3f);
        }
    }
}
