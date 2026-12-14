using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Sanguo.Data
{
    // The original top-level city remains readable by standalone local battle fixtures.
    // The same outer vertices drive the mesh generator, walls, stairs and site exclusions.
    [Serializable]
    public sealed class SystemCityRoster
    {
        [Serializable]
        public sealed class Landmark
        {
            public string cityId, displayName, art;
            public HexCoord center;
            public Vector2[] outer;
            public int stairSide;
            public float stairShift;
        }

        public Landmark[] regionalCities;

        public static SystemCityPlan[] Read(string json)
        {
            var original = JsonUtility.FromJson<SystemCityPlan>(json);
            var regions = JsonUtility.FromJson<SystemCityRoster>(json).regionalCities ?? Array.Empty<Landmark>();
            var result = new SystemCityPlan[1 + regions.Length];
            result[0] = original;
            var ids = new HashSet<string>(StringComparer.Ordinal) { original.cityId };
            for (int i = 0; i < regions.Length; i++)
            {
                var entry = regions[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.cityId) || !ids.Add(entry.cityId) ||
                    string.IsNullOrWhiteSpace(entry.displayName) || entry.outer == null ||
                    (entry.art != "Snow" && entry.art != "Dune" && entry.art != "Grove"))
                    throw new ArgumentException($"Invalid regional city at index {i}");
                result[i + 1] = new SystemCityPlan
                {
                    cityId = entry.cityId, center = entry.center, revision = 3, horizontalScale = 2,
                    DisplayName = entry.displayName, Art = entry.art, Outline = entry.outer,
                    StairSide = entry.stairSide, stairShift = entry.stairShift
                };
            }
            return result;
        }
    }

    [Serializable]
    public sealed class SystemCityPlan
    {
        [NonSerialized] public string DisplayName, Art;
        [NonSerialized] public Vector2[] Outline;
        [NonSerialized] public int StairSide = 1;
        public string cityId = "frontier";
        public HexCoord center = new(57, 573);
        public int revision = 1, innerRadius = 8, wallRings = 2, gateSide;
        public int horizontalScale = 1;
        public string gateName = "south";
        public PassageState initial = PassageState.Open;
        public float gateWidth = 2.4f, gateFraction = .5f;
        public float stairLength = 5.6f, stairWidth = 2, stairShift = .65f;
        public int hallRotation;
    }

    public sealed class CityPart
    {
        public readonly string Id;
        public readonly Vector2[] Polygon;
        public readonly RegionKind? Kind;
        public readonly Vector2 Rise;
        public readonly float Base;
        public float Height(Vector2 p) => Base + Vector2.Dot(p - Polygon[0], Rise);

        public CityPart(string id, RegionKind? kind, Vector2[] polygon, float height, Vector2 rise = default)
        {
            Id = id;
            Kind = kind;
            Polygon = polygon;
            Base = height;
            Rise = rise;
        }
    }

    public readonly struct CityEdge
    {
        public readonly string From, To;
        public readonly Vector2 A, B;
        public readonly float Height;

        public CityEdge(string from, string to, Vector2 a, Vector2 b, float height)
        {
            From = from;
            To = to;
            A = a;
            B = b;
            Height = height;
        }
    }

    public sealed class SystemCityGeometry
    {
        public readonly SystemCityDefinition Definition;
        public readonly Vector2 Center;
        public readonly int HorizontalScale;
        public readonly string DisplayName, Art;
        public readonly List<CityPart> Parts = new();
        public readonly List<CityEdge> OpenEdges = new();
        public readonly List<Vector2> Corners = new();
        public readonly List<Vector2> Clearance = new();
        public readonly Rect Bounds;
        public readonly string Signature;
        public readonly string BakeKey;
        private const float Row = .866025403784f;
        private const float Height = 4;
        private readonly string id;
        private readonly HashSet<string> identities = new(StringComparer.Ordinal);

        private void Require(bool valid, string message)
        {
            if (!valid) throw new ArgumentException($"{id} at {Center}: {message}");
        }

        private void Add(string local, RegionKind? kind, Vector2[] polygon, float height, Vector2 rise = default)
        {
            string key = id + ":" + local;
            Require(identities.Add(key), "duplicate " + key);
            Require(polygon.All(GridSpec.Finite), "invalid point " + key);
            Parts.Add(new CityPart(key, kind, polygon, height, rise));
        }

        // Intersect neighbouring inward offsets. The contour runs counter-clockwise from
        // the left end of the southern gate wall. Only convex, non-degenerate rings fit.
        private Vector2[] Inset(Vector2[] outer, float depth)
        {
            int count = outer.Length;
            Require(count >= 4 && count <= 12 && outer.All(p => GridSpec.Finite(p) && p.magnitude <= 40),
                "invalid outline");
            Require(Mathf.Abs(outer[0].y - outer[1].y) < .001f && outer[1].x > outer[0].x,
                "gate edge must face south");
            var normals = new Vector2[count];
            var inner = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                Vector2 edge = outer[(i + 1) % count] - outer[i];
                Vector2 normal = normals[i] = -Vector2.Perpendicular(edge.normalized);
                Require(edge.magnitude > 3 && Vector2.Dot(outer[i], normal) > depth, "short or reversed wall");
                for (int j = 0; j < count; j++)
                    if (j != i && j != (i + 1) % count)
                        Require(Vector2.Dot(normal, outer[j] - outer[i]) < -.01f, "non-convex wall");
            }
            for (int i = 0; i < count; i++)
            {
                var a = normals[(i + count - 1) % count];
                var b = normals[i];
                float d = 1 + Vector2.Dot(a, b);
                Require(d > .1f, "pinched corner");
                inner[i] = outer[i] - (a + b) * (depth / d);
            }
            return inner;
        }

        // Project the convex perimeter and a unit hex onto both sets of edge normals.
        // Keep every intersecting hex, including the courtyard, but leave cut corners free.
        private static HexFootprint OutlineFootprint(Vector2[] outline, int scale)
        {
            var vertices = outline.Select(v => v * scale).ToArray();
            int radius = Mathf.CeilToInt((vertices.Max(v => v.magnitude) + 1) / Row);
            var planes = new List<(Vector2 normal, float bound)>();
            void Include(Vector2 n)
            {
                float reach = Mathf.Max(Mathf.Abs(n.y) / Mathf.Sqrt(3),
                    .5f * Mathf.Abs(n.x) + Mathf.Abs(n.y) / (2 * Mathf.Sqrt(3)));
                planes.Add((n, vertices.Max(v => Vector2.Dot(v, n)) + reach));
            }
            for (int i = 0; i < vertices.Length; i++)
                Include(-Vector2.Perpendicular((vertices[(i + 1) % vertices.Length] - vertices[i]).normalized));
            for (int i = 0; i < 6; i++) Include(GridSpec.World.Center(new HexCoord(1, 0).Rotate(i)));
            bool Intersects(HexCoord cell)
            {
                var center = GridSpec.World.Center(cell);
                foreach (var plane in planes)
                    if (Vector2.Dot(center, plane.normal) > plane.bound + .0001f) return false;
                return true;
            }
            return new HexFootprint("perimeter", new HexCoord().Disk(radius).Where(Intersects), 0);
        }

        public SystemCityGeometry(SystemCityPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            Center = GridSpec.World.Center(plan.center);
            id = plan.cityId;
            DisplayName = plan.DisplayName ?? "边关城";
            Art = plan.Art;
            int scale = HorizontalScale = plan.horizontalScale;
            Require(scale == 1 || scale == 2, "unsupported horizontal scale");
            var gate = new SystemGate { localId = plan.gateName, side = plan.gateSide, fraction = plan.gateFraction,
                clearWidth = plan.gateWidth * scale, initial = plan.initial };
            Require(SystemGate.ValidId(id) && gate.Valid, "invalid gate " + gate.localId);
            Require(plan.revision >= 1 && plan.innerRadius >= 8 && plan.innerRadius <= 32 &&
                plan.wallRings >= 2 && plan.wallRings <= 4 && (uint)plan.hallRotation < 6, "unsupported layout");
            Vector2[] contour = plan.Outline;
            int sides = contour?.Length ?? 6;
            int stairSide = contour == null ? 1 : plan.StairSide;
            var inset = contour == null ? null : Inset(contour, plan.wallRings * Row);
            Require(contour == null || (gate.side == 0 && stairSide > 0 && stairSide * 2 < sides),
                "invalid stair or gate side");
            float half = plan.gateWidth / 2;
            float jamb = half + .55f;
            float span = plan.stairWidth * .5f;
            Require(span >= .75f && span <= 1.2f && plan.stairLength >= 4 &&
                (contour != null || plan.stairShift >= .5f), "stair clearance");
            // Scale the authored plan in its local plane. World hex spacing and unit radius stay fixed.
            int radius = Mathf.FloorToInt((plan.innerRadius + plan.wallRings + .5f) * scale);
            var footprint = contour == null ? new HexFootprint("perimeter", new HexCoord().Disk(radius), 0)
                : OutlineFootprint(contour, scale);
            for (int i = 0; i < sides; ++i)
            {
                int next = (i + 1) % sides;
                float theta = i * Mathf.PI / 3;
                Vector2 t = contour == null ? new Vector2(Mathf.Cos(theta), Mathf.Sin(theta))
                    : (contour[next] - contour[i]).normalized;
                Vector2 n = new(t.y, -t.x);
                float inner = inset == null ? (plan.innerRadius + .5f) * Row : Vector2.Dot(inset[i], n);
                float outer = inner + plan.wallRings * Row;
                float left = inset == null ? -inner / Mathf.Sqrt(3) : Vector2.Dot(inset[i], t);
                float right = inset == null ? -left : Vector2.Dot(inset[next], t);
                float startOuter = contour == null ? -outer / Mathf.Sqrt(3) : Vector2.Dot(contour[i], t);
                float endOuter = contour == null ? -startOuter : Vector2.Dot(contour[next], t);
                Require(right - left > 2, "inner wall too short");
                Vector2 P(float u, float v) => Center + t * (u * scale) + n * (v * scale);
                Vector2[] Strip(float left, float right, float start, float end) =>
                    new[] { P(left, start), P(right, start), P(right, end), P(left, end) };
                void Wall(string name, float l, float r, float lo, float ro) =>
                    Add(name, RegionKind.Wall, new[] { P(l, inner), P(r, inner), P(ro, outer), P(lo, outer) }, Height);
                string WallId(int side, bool right) => id + ":" + (side == gate.side ?
                    (right ? "wall-right" : "wall-left") : "wall-" + side);
                OpenEdges.Add(new CityEdge(WallId(i,true), WallId(next,false), P(right,inner), P(endOuter,outer), Height));
                Corners.Add(P(right, inner));
                Clearance.Add(P((right+endOuter)*.5f, (inner+outer)*.5f));
                if (i == gate.side)
                {
                    float middle = Mathf.Lerp(left, right, gate.fraction);
                    Require(half >= .75f && middle - jamb >= left + 1.1f && middle + jamb <= right - 1.1f,
                        "gate clearance " + gate.localId);
                    Wall("wall-left", left, middle-jamb, startOuter, middle-jamb);
                    Wall("wall-right", middle+jamb, right, middle+jamb, endOuter);
                    Add(gate.localId, RegionKind.Passage, Strip(middle-half, middle+half, inner, outer), 0);
                    Add("pier-left", null, Strip(middle-jamb, middle-half, inner, outer), Height + 1);
                    Add("pier-right", null, Strip(middle+half, middle+jamb, inner, outer), Height + 1);
                    string passage = gate.Id(id) + ":passage";
                    foreach (var v in new[] { inner, outer })
                        OpenEdges.Add(new CityEdge(passage, "ground", P(middle-half,v), P(middle+half,v), 0));
                    Clearance.Add(P(middle, outer + 1));
                    Clearance.Add(P(middle, inner - 1));
                }
                else Wall("wall-" + i, left, right, startOuter, endOuter);
                int relative = (i - gate.side + sides) % sides;
                if (relative != stairSide && relative != sides - stairSide) continue;
                float shift = (left + right) * .5f + (relative == stairSide ? plan.stairShift : -plan.stairShift);
                float foot = inner - plan.stairLength;
                Require(foot >= (contour == null ? 1.7f : .75f) &&
                    shift - span > left + .5f && shift + span < right - .5f, "stair clearance");
                Add("stair-" + i, RegionKind.Stair, Strip(shift-span, shift+span, foot, inner),
                    0, n * (Height / (scale * plan.stairLength)));
                string stair = id + ":stair-" + i;
                OpenEdges.Add(new CityEdge(stair, "ground", P(shift-span,foot), P(shift+span,foot), 0));
                OpenEdges.Add(new CityEdge(stair, WallId(i,false), P(shift-span,inner), P(shift+span,inner), Height));
                Clearance.Add(P(shift, foot - .75f));
            }
            HexCoord hall = new HexCoord(-2, 4).Rotate(gate.side);
            var offsets = new[] { new HexCoord(), new HexCoord(1,0), new HexCoord(0,1) };
            var building = new HexFootprint("hall", offsets, plan.hallRotation);
            foreach (var cell in building.At(hall))
            {
                Vector2 anchor = Center + GridSpec.World.Center(cell) * scale;
                Add("hall-" + cell.q + "-" + cell.r, null, Enumerable.Range(0, 6).Select(k =>
                {
                    float angle = (k + .5f) * Mathf.PI / 3;
                    return anchor + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (scale / Mathf.Sqrt(3));
                }).ToArray(), 2.5f);
            }
            for (int i = 0; i < Parts.Count; ++i)
                for (int j = 0; j < i; ++j)
                {
                    var left = Parts[i];
                    var right = Parts[j];
                    Require(Separated(left.Polygon, right.Polygon) || Separated(right.Polygon, left.Polygon),
                        "overlap " + left.Id + " / " + right.Id);
                }
            float extent = contour == null ? radius + 1 : contour.Max(v => v.magnitude) * scale + 1;
            Bounds = new Rect(Center - Vector2.one * extent, Vector2.one * extent * 2);
            var regions = Parts.Where(x => x.Kind.HasValue).Select(x => new MarchRegion
            {
                kind = x.Kind.Value, regionId = x.Kind == RegionKind.Passage ? x.Id + ":passage" : x.Id,
                polygon = x.Polygon, height = x.Height
            }).ToArray();
            foreach (var region in regions)
            {
                region.entrances = OpenEdges.Where(e => e.From == region.regionId || e.To == region.regionId)
                    .Select(e => e.From == region.regionId ? e.To : e.From).ToArray();
                Require(region.entrances.Length > 0, "disconnected " + region.regionId);
            }
            Definition = new SystemCityDefinition
            {
                cityId = id, geometryRevision = plan.revision, worldHex = new WorldHex(plan.center),
                footprint = footprint, buildings = new[] { building }, gates = new[] { gate },
                regions = regions, stairs = regions.Where(x => x.kind == RegionKind.Stair).ToArray(),
                wallContours = regions.Where(x => x.kind == RegionKind.Wall).Select(x => x.polygon).ToArray()
            };
            Signature = Canonical();
            BakeKey = NavigationInputs(plan);
        }

        // The persisted WebGL catalog must match Mono as well as IL2CPP. Hash authored
        // values before computing normals and projecting large world-space coordinates.
        // Bump the algorithm revision if the outline/portal construction changes.
        private static string NavigationInputs(SystemCityPlan plan)
        {
            var key = new StringBuilder("city-shape-v1|").Append(plan.cityId).Append('|').Append(plan.gateName);
            void Integer(int n) => key.Append('|').Append(n.ToString(CultureInfo.InvariantCulture));
            void Number(float f) => Integer(BitConverter.SingleToInt32Bits(f));
            Integer(plan.revision);
            Integer(plan.center.q);
            Integer(plan.center.r);
            Integer(plan.innerRadius);
            Integer(plan.wallRings);
            Integer(plan.horizontalScale);
            Integer(plan.hallRotation);
            Integer(plan.gateSide);
            Number(plan.gateFraction);
            Number(plan.gateWidth);
            Number(plan.stairLength);
            Number(plan.stairWidth);
            Number(plan.stairShift);
            if (plan.Outline != null)
            {
                Integer(plan.StairSide);
                Integer(plan.Outline.Length);
                foreach (var vertex in plan.Outline)
                {
                    Number(vertex.x);
                    Number(vertex.y);
                }
            }
            return key.ToString();
        }

        // Convex parts may share edges, never interior points.
        private static bool Separated(Vector2[] a, Vector2[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                var start = a[i];
                var edge = a[(i+1)%a.Length] - start;
                Vector2 axis = Vector2.Perpendicular(edge).normalized;
                float Projection(Vector2 p) => Vector2.Dot(p-start, axis);
                if (a.Max(Projection) <= b.Min(Projection) + .0005f ||
                    b.Max(Projection) <= a.Min(Projection) + .0005f) return true;
            }
            return false;
        }

        private string Canonical()
        {
            var text = new StringBuilder("single-layer:1|").Append(id).Append('|').Append(Definition.geometryRevision);
            void Number(float f) => text.Append('|').Append(f.ToString("F5", CultureInfo.InvariantCulture));
            foreach (var cell in Definition.footprint.At(Definition.worldHex.Cell))
                text.Append('|').Append(cell.q).Append(',').Append(cell.r);
            foreach (var part in Parts.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                text.Append('|').Append(part.Id).Append('|').Append(part.Kind);
                foreach (var v in part.Polygon)
                {
                    Number(v.x);
                    Number(v.y);
                    Number(part.Height(v));
                }
            }
            foreach (var e in OpenEdges)
            {
                text.Append('|').Append(e.From).Append('>').Append(e.To);
                Number(e.A.x);
                Number(e.A.y);
                Number(e.B.x);
                Number(e.B.y);
                Number(e.Height);
            }
            return text.ToString();
        }
    }
}
