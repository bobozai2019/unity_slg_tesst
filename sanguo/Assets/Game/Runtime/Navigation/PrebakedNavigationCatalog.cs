using System;
using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;
using UnityEngine.AI;

namespace Sanguo.Navigation
{
    [Serializable]
    public sealed class PrebakedRegionRecord
    {
        public string regionId;
        public Rect boundsUV;
        public int firstData;
        public int dataCount;
        public List<string> surfaceIds = new();
    }

    [Serializable]
    public sealed class PrebakedRegionLink
    {
        public string portalId;
        public Vector3 fromUVH;
        public Vector3 toUVH;
        public float width;
    }

    [CreateAssetMenu(menuName = "Sanguo/Prebaked Navigation Catalog")]
    public sealed class PrebakedNavigationCatalog : ScriptableObject
    {
        public const int FormatVersion = 3;
        public int formatVersion = FormatVersion;
        public string mapId;
        public string sourceHash;
        public int compilerVersion;
        public int worldRevision;
        public float agentRadius = .5f;
        public string movementMedium = "land";
        public string unityVersion;
        public int buildTileSize = 128;
        public List<NavMeshData> data = new();
        public List<PrebakedRegionLink> regionLinks = new();
        public List<PrebakedRegionRecord> regions = new();
        public List<HillRoad> hillRoads = new();

        public void Validate(MapDefinition map, float radius, string medium)
        {
            ValidateIdentity(map.mapId, map.sourceHash, map.compilerVersion, map.worldRevision, radius, medium);
        }

        public void ValidateIdentity(string id, string hash, int compiler, int revision, float radius, string medium)
        {
            if (formatVersion != FormatVersion || mapId != id || sourceHash != hash ||
                compilerVersion != compiler || worldRevision != revision ||
                agentRadius != radius || movementMedium != medium || unityVersion != Application.unityVersion ||
                data == null || data.Count == 0 || data.Exists(x => x == null))
                throw new InvalidOperationException("Missing or stale prebuilt navigation: " + id);
            if (id != "four-biomes-world") return;
            if (regions == null || regions.Count == 0 || regionLinks == null || regionLinks.Count == 0)
                throw new InvalidOperationException("Missing four biomes regions or links");
            int next = 0;
            foreach (var region in regions)
            {
                if (region == null || region.firstData != next || region.dataCount <= 0 ||
                    region.dataCount > data.Count - next || region.surfaceIds == null ||
                    region.boundsUV.width <= 0 || region.boundsUV.height <= 0)
                    throw new InvalidOperationException("Invalid four biomes navigation region");
                next += region.dataCount;
            }
            if (next != data.Count)
                throw new InvalidOperationException("Incomplete four biomes navigation coverage");
        }
    }
}
