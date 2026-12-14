using System;
using UnityEngine;

namespace Sanguo.Data
{
    public enum CityError
    {
        None, OutOfBounds, Unstandable, Unreachable, Stale, Occupied, InvalidTarget,
        Configuration, Storage, NotReady, Forbidden, MissingTemplate, RecoveryRequired
    }

    public readonly struct SiteResult
    {
        public readonly int Revision;
        public readonly string ConflictCityId;
        private readonly CityError reason;
        private readonly bool initialized;
        public CityError Reason => initialized ? reason : CityError.NotReady;
        public bool Allowed => Reason == CityError.None && Revision >= 0 && ConflictCityId == null;

        public SiteResult(int revision, CityError reason, string conflictCityId = null)
        {
            if (revision < 0 || (conflictCityId != null && reason != CityError.Occupied))
                throw new ArgumentException("Inconsistent site result");
            Revision = revision;
            this.reason = reason;
            initialized = true;
            ConflictCityId = conflictCityId;
        }
    }

    public interface IWorldSiteQuery
    {
        SiteResult Check(Vector2 worldXZ, int expectedRevision);
    }

    [Serializable]
    public sealed class PlayerWorldPoint
    {
        public string cityId;
        public Vector2 anchorXZ;
        public int anchorRevision;

        public bool Valid => !string.IsNullOrWhiteSpace(cityId) && GridSpec.Finite(anchorXZ) && anchorRevision >= 0;
    }

    [Serializable]
    public sealed class CityBuilding
    {
        public int id, type, rotation;
        public string templateId;
        public LocalHex localHex;
        public bool decoration;
        public int Size => HexHomeLayout.Size(type);
        public Vector3 Center => HexHomeLayout.Center(localHex);
        public CityBuilding Copy() => (CityBuilding)MemberwiseClone();
    }

    [Serializable]
    public sealed class CityLayoutV2
    {
        public int schemaVersion = 2;
        public int layoutRevision, level, innerRadius, wallRings;
        public CityBuilding[] buildings;
    }

    public enum SaveSource { Committed, Legacy, Initial, Recover }

    public static class CitySavePolicy
    {
        public static SaveSource Select(bool validCommit, bool anyCommit, bool migrated,
            bool suspicious, bool hasLegacy)
        {
            if (validCommit) return SaveSource.Committed;
            if (anyCommit || migrated || suspicious) return SaveSource.Recover;
            return hasLegacy ? SaveSource.Legacy : SaveSource.Initial;
        }
    }

    public enum PassageState { Open, PendingClose, Closed, Destroyed }
    public enum RegionKind { Ground, Wall, Passage, Stair, Plateau, Ramp }
    public enum HitKind { None, Surface, Gatehouse, Unit }
    public enum InputOwner { None, Map, Order, Management }

    public sealed class SystemGate
    {
        public string localId;
        public int side;
        public float fraction, clearWidth;
        public PassageState initial;

        internal static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            foreach (char c in id)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' ||
                      c >= '0' && c <= '9' || c == '-' || c == '_')) return false;
            return true;
        }

        public string Id(string cityId)
        {
            if (!ValidId(cityId) || !ValidId(localId)) throw new ArgumentException("Invalid gate identity");
            return cityId + ":" + localId;
        }

        public bool Valid => ValidId(localId) && (uint)side < 6 && fraction >= 0 && fraction <= 1 &&
            clearWidth > 1 && !float.IsInfinity(clearWidth) &&
            (initial == PassageState.Open || initial == PassageState.Closed || initial == PassageState.Destroyed);
    }

    public sealed class MarchRegion
    {
        public string regionId;
        public RegionKind kind;
        public Vector2[] polygon;
        public string[] entrances;
        public Func<Vector2, float> height;
    }

    public sealed class SystemCityDefinition
    {
        public string cityId;
        public WorldHex worldHex;
        public int geometryRevision;
        public HexFootprint footprint;
        public HexFootprint[] buildings;
        public Vector2[][] wallContours;
        public SystemGate[] gates;
        public MarchRegion[] stairs, regions;
    }

    public readonly struct MarchVersion : IEquatable<MarchVersion>
    {
        public readonly int epoch, geometry, navigation, permission, occupancy, target;

        public MarchVersion(int epoch, int geometry, int navigation, int permission, int occupancy, int target)
        {
            if (epoch < 0 || geometry < 0 || navigation < 0 || permission < 0 || occupancy < 0 || target < 0)
                throw new ArgumentOutOfRangeException(nameof(epoch), "Revisions must be nonnegative");
            this.epoch = epoch;
            this.geometry = geometry;
            this.navigation = navigation;
            this.permission = permission;
            this.occupancy = occupancy;
            this.target = target;
        }

        public bool Equals(MarchVersion other) => epoch == other.epoch && geometry == other.geometry &&
            navigation == other.navigation && permission == other.permission &&
            occupancy == other.occupancy && target == other.target;
        public override bool Equals(object obj) => obj is MarchVersion other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(epoch, geometry, navigation, permission, occupancy, target);
    }

    public readonly struct MarchTarget
    {
        public readonly HitKind Kind;
        public readonly string RegionId, ObjectId;
        public readonly Vector2 WorldXZ;
        public readonly Vector2Int FineKey;
        public readonly WorldHex Hex;
        public readonly Vector3 UVH;

        public MarchTarget(HitKind kind, string regionId, string objectId, Vector2 xz, float height, Vector2 origin)
        {
            if ((kind != HitKind.Surface && kind != HitKind.Unit) || string.IsNullOrWhiteSpace(regionId) ||
                (kind == HitKind.Unit && string.IsNullOrWhiteSpace(objectId)) ||
                !GridSpec.Finite(xz) || !GridSpec.Finite(origin) || float.IsNaN(height) || float.IsInfinity(height))
                throw new ArgumentException("Invalid march target");
            Kind = kind;
            RegionId = regionId;
            ObjectId = objectId;
            int Quantize(float value) => checked((int)Math.Round(value * 10.0, MidpointRounding.AwayFromZero));
            FineKey = new Vector2Int(Quantize(xz.x), Quantize(xz.y));
            WorldXZ = kind == HitKind.Surface ? (Vector2)FineKey / 10 : xz;
            Hex = GridSpec.WorldAt(WorldXZ);
            UVH = new Vector3(WorldXZ.x - origin.x, WorldXZ.y - origin.y, height);
        }
    }

    public static class MarchRules
    {
        public static bool CanEnter(PassageState state, bool currentOccupant) =>
            state == PassageState.Open || state == PassageState.Destroyed ||
            (state == PassageState.PendingClose && currentOccupant);

        public static PassageState Request(PassageState current, bool open, bool occupied)
        {
            if (current == PassageState.Destroyed) return current;
            if (open) return PassageState.Open;
            return occupied && current != PassageState.Closed ? PassageState.PendingClose : PassageState.Closed;
        }

        public static InputOwner Receiver(bool cancelled, bool managing, bool ordering) =>
            cancelled ? InputOwner.None : managing ? InputOwner.Management : ordering ? InputOwner.Order : InputOwner.Map;
    }
}
