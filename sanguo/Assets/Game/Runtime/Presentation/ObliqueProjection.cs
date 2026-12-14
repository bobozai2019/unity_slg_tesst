using System;
using UnityEngine;

namespace Sanguo.Presentation
{
    // UVH are logical metres. Returned XY are Unity display units, at 64 PPU.
    public static class ObliqueProjection
    {
        public const string ProfileId = "fixed_oblique_v2";
        public const float PixelsPerUnit = 64f;
        public static readonly float HeightScale = Mathf.Sqrt(1.5f);

        public static Vector2 Project(Vector3 uvh)
        {
            return new Vector2(uvh.x - uvh.y, (uvh.x + uvh.y) * 0.5f + HeightScale * uvh.z);
        }

        // h = baseHeight + slopeU*u + slopeV*v, including sloped stair surfaces.
        public static Vector3 Unproject(Vector2 xy, float baseHeight, Vector2 slope)
        {
            float determinant = 1f + HeightScale * (slope.x + slope.y);
            if (Mathf.Abs(determinant) < 0.00001f)
            {
                throw new ArgumentException("Surface is edge-on to the projection.");
            }
            float v = (xy.y - HeightScale * baseHeight - (0.5f + HeightScale * slope.x) * xy.x) / determinant;
            float u = xy.x + v;
            return new Vector3(u, v, baseHeight + slope.x * u + slope.y * v);
        }

        public static int DirectionIndex(Vector2 heading, int previous = 0)
        {
            if (heading.sqrMagnitude < 0.000001f) return previous;
            Vector2 direction = Project(new Vector3(heading.x, heading.y, 0));
            return Mathf.FloorToInt((Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg + 382.5f) / 45f) % 8;
        }

        public static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
