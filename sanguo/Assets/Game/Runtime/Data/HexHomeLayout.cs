using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanguo.Data
{
    public sealed class HexHomeLayout
    {
        public static readonly GridSpec Grid = GridSpec.Local("player", Vector2.zero, .27f, 1);
        public const int FirstBuildType = 30, BuildTypeCount = 10;
        // One permanent ID per optional building. Never renumber v1/v2 starter buildings.
        private const int BuildIdBase = 1000;
        public static bool Buildable(int type) => type >= FirstBuildType && type < FirstBuildType + BuildTypeCount;
        private readonly Dictionary<int, PlayerCityLayout.Building> catalog;
        private readonly HashSet<HexCoord> roads;
        private readonly HashSet<HexCoord> forbidden;

        public HexHomeLayout(PlayerCityLayout initial, IEnumerable<HexCoord> roads = null,
            IEnumerable<HexCoord> forbidden = null)
        {
            if (initial?.buildings == null || initial.buildings.Length == 0)
                throw new ArgumentException("Missing building catalog");
            catalog = initial.buildings.ToDictionary(b => b.id);
            this.roads = new HashSet<HexCoord>(roads ?? Array.Empty<HexCoord>());
            this.forbidden = new HashSet<HexCoord>(forbidden ?? Array.Empty<HexCoord>());
            foreach (var b in catalog.Values)
                if (b.id <= 0 || Size(b.type) != b.size || b.size < 0)
                    throw new ArgumentException("Missing template for " + b.id);
        }

        public static int Size(int type) => type switch
        {
            8 or 6 => 0,
            1 => 9,
            7 or 15 or (>= 30 and <= 35) => 6,
            14 => 5,
            9 => 7,
            29 or 51 or 52 or 53 or (>= 36 and <= 39) => 3,
            _ => -1
        };

        public static Vector3 Center(LocalHex hex)
        {
            Vector2 p = Grid.Center(hex.cell);
            return new Vector3(p.x, .01f, p.y);
        }

        public static IEnumerable<HexCoord> Cells(CityBuilding building)
        {
            if (building.decoration) yield break;
            var anchor = building.localHex.cell;
            yield return anchor;
            if (building.type == 14)
            {
                yield return anchor.Neighbor(building.rotation);
                yield return anchor.Neighbor((building.rotation + 1) % 6);
            }
            else if (Size(building.type) >= 6)
                for (int i = 0; i < 6; i++) yield return anchor.Neighbor(i);
        }

        public bool Reserved(HexCoord cell) => roads.Contains(cell) || forbidden.Contains(cell);

        public int FreeCount(CityLayoutV2 layout)
        {
            var occupied = new HashSet<HexCoord>(layout.buildings.SelectMany(Cells));
            return new HexCoord().Disk(layout.innerRadius).Count(c => !Reserved(c) && !occupied.Contains(c));
        }

        private bool MatchesType(CityBuilding b) => catalog.TryGetValue(b.id, out var original)
            ? b.type == original.type
            : Buildable(b.type) && b.id == BuildIdBase + b.type;

        private bool Known(CityBuilding b) => b != null && MatchesType(b) &&
            b.templateId == "building-" + b.type && b.decoration == (Size(b.type) == 0) &&
            (uint)b.rotation < 6 && b.localHex.cell.q >= -12 && b.localHex.cell.q <= 12 &&
            b.localHex.cell.r >= -12 && b.localHex.cell.r <= 12;

        public CityBuilding NewBuilding(CityLayoutV2 layout, int type, HexCoord near)
        {
            if (!Buildable(type) || layout.buildings.Any(b => b.type == type)) return null;
            var building = new CityBuilding { id = BuildIdBase + type, type = type, templateId = "building-" + type };
            var used = new HashSet<HexCoord>(layout.buildings.SelectMany(Cells));
            foreach (var cell in new HexCoord().Disk(layout.innerRadius).OrderBy(c => c.Distance(near)))
            {
                building.localHex = new LocalHex(cell);
                if (CheckCells(layout, building, used, out _) == CityError.None) return building;
            }
            return null;
        }

        public CityError Check(CityLayoutV2 layout, CityBuilding candidate, int revision, out HexCoord failed)
        {
            failed = default;
            if (layout.layoutRevision != revision) return CityError.Stale;
            if (candidate == null || candidate.decoration || !MatchesType(candidate) ||
                candidate.templateId != "building-" + candidate.type) return CityError.MissingTemplate;
            failed = candidate.localHex.cell;
            if (!Known(candidate)) return CityError.Configuration;
            var used = new HashSet<HexCoord>();
            foreach (var b in layout.buildings)
                if (b != null && b.id != candidate.id) used.UnionWith(Cells(b));
            return CheckCells(layout, candidate, used, out failed);
        }

        private CityError CheckCells(CityLayoutV2 layout, CityBuilding candidate, HashSet<HexCoord> used, out HexCoord failed)
        {
            failed = default;
            foreach (var cell in Cells(candidate))
            {
                failed = cell;
                if (cell.Radius > layout.innerRadius) return CityError.OutOfBounds;
                if (Reserved(cell)) return CityError.Forbidden;
                if (used.Contains(cell)) return CityError.Occupied;
            }
            return CityError.None;
        }

        public bool Valid(CityLayoutV2 layout)
        {
            if (layout?.buildings == null || layout.schemaVersion != 2 || layout.layoutRevision < 0 ||
                layout.buildings.Length < catalog.Count || layout.buildings.Length > catalog.Count + BuildTypeCount ||
                layout.level < 1 || layout.level > 3 ||
                layout.innerRadius != 6 + 2 * layout.level || layout.wallRings < 2 || layout.wallRings > 3)
                return false;
            var ids = new HashSet<int>();
            var occupied = new HashSet<HexCoord>();
            foreach (var b in layout.buildings)
            {
                if (!Known(b) || !ids.Add(b.id)) return false;
                foreach (var cell in Cells(b))
                    if (cell.Radius > layout.innerRadius || Reserved(cell) || !occupied.Add(cell)) return false;
            }
            return catalog.Keys.All(ids.Contains);
        }

        public CityLayoutV2 ConvertLegacy(PlayerCityLayout legacy, out List<int> adjusted, out int failedId)
        {
            adjusted = new List<int>();
            failedId = -1;
            if (legacy?.buildings == null || legacy.buildings.Length != catalog.Count) return null;
            var layout = new CityLayoutV2 { level = 1, innerRadius = 8, wallRings = 2,
                buildings = new CityBuilding[catalog.Count] };
            var ids = new HashSet<int>();
            int index = 0;
            foreach (var old in legacy.buildings.OrderBy(b => b.id))
            {
                failedId = old.id;
                if (!catalog.TryGetValue(old.id, out var expected) || old.type != expected.type ||
                    old.size != expected.size || !ids.Add(old.id) || old.x < -20 || old.x > 21 || old.z < -20 || old.z > 21)
                    return null;
                var preferred = Grid.Resolve(new Vector2(old.Center.x, old.Center.z));
                var building = new CityBuilding { id = old.id, type = old.type, templateId = "building-" + old.type,
                    decoration = old.size == 0, localHex = new LocalHex(preferred) };
                if (!building.decoration && Check(layout, building, 0, out _) != CityError.None)
                {
                    bool placed = false;
                    foreach (var cell in new HexCoord().Disk(layout.innerRadius)
                        .OrderBy(c => c.Distance(preferred)).ThenBy(c => c.q).ThenBy(c => c.r))
                    {
                        building.localHex = new LocalHex(cell);
                        if (Check(layout, building, 0, out _) != CityError.None) continue;
                        placed = true;
                        break;
                    }
                    if (!placed) return null;
                    adjusted.Add(old.id);
                }
                layout.buildings[index++] = building;
            }
            failedId = -1;
            return Valid(layout) ? layout : null;
        }
    }
}
