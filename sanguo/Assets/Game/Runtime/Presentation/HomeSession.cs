using System;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed class HomeSession
    {
        private readonly CitySaveStore store;
#if UNITY_EDITOR || SANGUO_GM
        internal bool IsSandbox { get; }
#endif
        private readonly IWorldSiteQuery sites;
        public HexHomeLayout Rules { get; }
        public CitySave State { get; private set; }
        public CityError Error { get; private set; }
        public int FailedBuilding { get; private set; }
        public bool NeedsSite { get; private set; }
        public bool NeedsApproval { get; private set; }
        public bool Ready => State != null && !NeedsSite && !NeedsApproval;
        public int SiteRevision { get; private set; }
        public string ConflictId { get; private set; }
        public int[] Adjusted { get; private set; } = Array.Empty<int>();

        public HomeSession(PlayerCityLayout initial, ICityStorage storage, IWorldSiteQuery sites)
        {
            this.sites = sites;
            Rules = new HexHomeLayout(initial);
            store = new CitySaveStore(storage, Rules);
#if UNITY_EDITOR || SANGUO_GM
            IsSandbox = storage is GMMemoryStorage;
#endif
            try
            {
                var source = store.Load(out var save, false);
                if (source == SaveSource.Recover)
                {
                    Error = CityError.RecoveryRequired;
                    return;
                }
                if (save == null)
                {
                    var data = source == SaveSource.Legacy ?
                        JsonUtility.FromJson<PlayerCityLayout>(storage.GetString(CitySaveStore.Legacy)) : initial;
                    var layout = Rules.ConvertLegacy(data, out var adjusted, out int id);
                    if (layout == null)
                    {
                        FailedBuilding = id;
                        Error = CityError.RecoveryRequired;
                        return;
                    }
                    Adjusted = adjusted.ToArray();
                    NeedsApproval = source == SaveSource.Legacy;
                    save = new CitySave { layout = layout, point = new PlayerWorldPoint {
                        cityId = "player", anchorXZ = new Vector2(data.worldX, data.worldZ) } };
                }
                State = save;
                RefreshSite();
                if (Ready && source == SaveSource.Committed) store.Load(out _);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("City load failed: " + ex.Message);
                State = null;
                Error = CityError.RecoveryRequired;
            }
        }

        public void RefreshSite()
        {
            if (State == null) return;
            var found = sites.Check(State.point.anchorXZ, SiteRevision);
            SiteRevision = found.Revision;
            if (found.Reason == CityError.Stale) found = sites.Check(State.point.anchorXZ, SiteRevision);
            Error = found.Reason;
            ConflictId = found.ConflictCityId;
            NeedsSite = !found.Allowed;
        }

        public SiteResult Preview(Vector2 xz)
        {
            var result = sites.Check(xz, SiteRevision);
            SiteRevision = result.Revision;
            ConflictId = result.ConflictCityId;
            Error = result.Reason;
            return result;
        }

        public bool Commit(Vector2? relocation, CityLayoutV2 proposed, int expectedSite,
            long expectedSequence, string operation)
        {
            if (State == null) return false;
            if (State.operation == operation && !string.IsNullOrEmpty(operation)) return true;
            if (expectedSequence != State.sequence || (proposed != null &&
                (proposed.layoutRevision != State.layout.layoutRevision + 1 || relocation.HasValue)))
            {
                Error = CityError.Stale;
                return false;
            }
            var check = sites.Check(relocation ?? State.point.anchorXZ, expectedSite);
            SiteRevision = check.Revision;
            ConflictId = check.ConflictCityId;
            if (!check.Allowed || expectedSite != check.Revision)
            {
                Error = check.Allowed ? CityError.Stale : check.Reason;
                return false;
            }
            var point = State.point;
            if (relocation.HasValue)
                point = new PlayerWorldPoint { cityId = point.cityId, anchorXZ = relocation.Value,
                    anchorRevision = checked(point.anchorRevision + 1) };
            var candidate = new CitySave { point = point, layout = proposed ?? State.layout };
            Error = store.Publish(candidate, expectedSequence, operation, out var saved);
            if (Error != CityError.None) return false;
            State = saved;
            NeedsSite = NeedsApproval = false;
            return true;
        }

        public CityLayoutV2 NextLayout()
        {
            var copy = JsonUtility.FromJson<CityLayoutV2>(JsonUtility.ToJson(State.layout));
            copy.layoutRevision++;
            return copy;
        }
    }

    public sealed class TerrainSiteQuery : IWorldSiteQuery
    {
        private readonly byte[] terrain;
        public TerrainSiteQuery(byte[] terrain) => this.terrain = terrain;

        public SiteResult Check(Vector2 worldXZ, int expectedRevision)
        {
            if (terrain == null || terrain.Length != 528 * 960) return new SiteResult(0, CityError.NotReady);
            if (expectedRevision != 0) return new SiteResult(0, CityError.Stale);
            if (!GridSpec.Finite(worldXZ) || worldXZ.x < -198 || worldXZ.x >= 858 ||
                worldXZ.y < -480 || worldXZ.y >= 1440) return new SiteResult(0, CityError.OutOfBounds);
            bool valid = PlayerCityLayout.TrySite(terrain, new Vector3(worldXZ.x, 0, worldXZ.y), out var point);
            if (point.x != worldXZ.x || point.z != worldXZ.y) return new SiteResult(0, CityError.InvalidTarget);
            return new SiteResult(0, valid ? CityError.None : CityError.Unstandable);
        }
    }
}
