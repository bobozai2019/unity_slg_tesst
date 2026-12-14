using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    public sealed class SystemCityIndex : IWorldSiteQuery
    {
        private readonly IWorldSiteQuery terrain;
        private readonly Func<Vector2, bool> supportsConstruction;
        private Dictionary<HexCoord, string> owners;
        private HashSet<HexCoord> forbidden;
        public int Revision { get; private set; }
        public int Count => owners?.Count ?? 0;

        public SystemCityIndex(IWorldSiteQuery terrain, Func<Vector2, bool> supportsConstruction)
        {
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            this.supportsConstruction = supportsConstruction ?? throw new ArgumentNullException(nameof(supportsConstruction));
        }

        public bool Publish(IEnumerable<SystemCityPlan> plans, IEnumerable<HexCoord> exclusions, out string error)
        {
            try
            {
                if (plans == null || exclusions == null) throw new ArgumentException("Missing world data");
                var next = new Dictionary<HexCoord, string>();
                var denied = new HashSet<HexCoord>(exclusions);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var plan in plans)
                {
                    var layout = new SystemCityGeometry(plan);
                    var city = layout.Definition;
                    if (!ids.Add(city.cityId))
                        throw new ArgumentException($"Duplicate city {city.cityId} at {layout.Center}");
                    foreach (var cell in city.footprint.At(plan.center))
                    {
                        Vector2 p = GridSpec.World.Center(cell);
                        if (!supportsConstruction(p) || denied.Contains(cell))
                            throw new ArgumentException($"{city.cityId} at {cell}: unsuitable terrain");
                        if (!next.TryAdd(cell, city.cityId))
                            throw new ArgumentException($"{city.cityId} at {cell}: occupied by {next[cell]}");
                    }
                    foreach (var p in layout.Clearance)
                        for (int i = 0; i < 7; ++i)
                        {
                            float angle = i * Mathf.PI / 3;
                            Vector2 sample = i == 6 ? p : p + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * .5f;
                            if (!supportsConstruction(sample) || denied.Contains(GridSpec.World.Resolve(sample)))
                                throw new ArgumentException($"{city.cityId} at {sample}: no clearance");
                        }
                }
                int updated = checked(Revision + 1);
                owners = next;
                forbidden = denied;
                Revision = updated;
                error = null;
                return true;
            }
            catch (Exception failure) when (failure is ArgumentException || failure is OverflowException)
            {
                error = failure.Message;
                return false;
            }
        }

        public SiteResult Check(Vector2 worldXZ, int expectedRevision)
        {
            if (owners == null) return new SiteResult(Revision, CityError.NotReady);
            if (expectedRevision != Revision) return new SiteResult(Revision, CityError.Stale);
            var land = terrain.Check(worldXZ, 0);
            if (!land.Allowed) return new SiteResult(Revision, land.Reason, land.ConflictCityId);
            var key = GridSpec.World.Resolve(worldXZ);
            if (owners.TryGetValue(key, out string id)) return new SiteResult(Revision, CityError.Occupied, id);
            return new SiteResult(Revision, forbidden.Contains(key) ? CityError.Forbidden : CityError.None);
        }
    }
}

