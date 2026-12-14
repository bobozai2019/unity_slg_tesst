using System;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class PlayerCityLayout
    {
        [Serializable]
        public struct Building
        {
            public int id, type, x, z, size;
            public Vector3 Center => size == 0 ? Vector3.zero :
                new Vector3(x * .1f + (size - 1) * .05f, .01f, z * .1f + (size - 1) * .05f);
        }

        public int worldX = 327, worldZ = 477;
        public Building[] buildings;

        public bool CanMove(Building candidate)
        {
            int w = candidate.size;
            if (w <= 0 || candidate.x < -20 || candidate.z < -20 ||
                candidate.x > 21 - w || candidate.z > 21 - w) return false;
            foreach (Building other in buildings)
            {
                if (other.size == 0 || other.id == candidate.id) continue;
                if (candidate.x < other.x + other.size && candidate.x + w > other.x &&
                    candidate.z < other.z + other.size && candidate.z + w > other.z) return false;
            }
            return true;
        }

        // The player marker owns only its sampled point. Terrain passability is a separate query.
        public static bool TrySite(byte[] terrain, Vector3 point, out Vector3 site)
        {
            site = default;
            if (terrain == null || terrain.Length != 528 * 960 ||
                !GridSpec.Finite(new Vector2(point.x, point.z)) ||
                point.x < -198 || point.x >= 858 || point.z < -480 || point.z >= 1440) return false;
            int x = Mathf.FloorToInt(point.x / 2) * 2 + 1;
            int z = Mathf.FloorToInt(point.z / 2) * 2 + 1;
            int height = terrain[(z + 479) / 2 * 528 + (x + 197) / 2];
            site = new Vector3(x, (height - 20) * .1f + .1f, z);
            return height != 0;
        }
    }
}
