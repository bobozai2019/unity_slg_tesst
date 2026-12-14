using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public struct HexCoord : IEquatable<HexCoord>
    {
        public int q, r;
        public int S => checked(-q - r);
        public int Radius => Math.Max(Math.Abs(q), Math.Max(Math.Abs(r), Math.Abs(S)));

        public HexCoord(int q, int r)
        {
            this.q = q;
            this.r = r;
        }

        public static HexCoord operator +(HexCoord a, HexCoord b) =>
            new(checked(a.q + b.q), checked(a.r + b.r));

        public int Distance(HexCoord other) =>
            new HexCoord(checked(q - other.q), checked(r - other.r)).Radius;

        public HexCoord Rotate(int steps)
        {
            if ((uint)steps >= 6) throw new ArgumentOutOfRangeException(nameof(steps));
            var cell = this;
            for (int i = 0; i < steps; i++)
                cell = new HexCoord(checked(-cell.r), checked(cell.q + cell.r));
            return cell;
        }

        public HexCoord Neighbor(int side) => this + new HexCoord(1, 0).Rotate(side);

        public IEnumerable<HexCoord> Disk(int radius)
        {
            if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
            for (int dq = -radius; dq <= radius; dq++)
            for (int dr = Math.Max(-radius, -radius - dq); dr <= Math.Min(radius, radius - dq); dr++)
                yield return this + new HexCoord(dq, dr);
        }

        public bool Equals(HexCoord other) => q == other.q && r == other.r;
        public override bool Equals(object other) => other is HexCoord value && Equals(value);
        public override int GetHashCode() => HashCode.Combine(q, r);
        public override string ToString() => $"({q},{r})";
    }

    public readonly struct WorldHex
    {
        public readonly HexCoord Cell;
        public WorldHex(HexCoord cell) => Cell = cell;
    }

    [Serializable]
    public struct LocalHex
    {
        public HexCoord cell;
        public LocalHex(HexCoord cell) => this.cell = cell;
    }

    public sealed class GridSpec
    {
        private const double RowHeight = 0.86602540378443864676;
        public static readonly GridSpec World = new("world", Vector2.zero, 1, 1);
        public string SpaceId { get; }
        public Vector2 OriginXZ { get; }
        public float Spacing { get; }
        public int Revision { get; }

        private GridSpec(string id, Vector2 origin, float spacing, int revision)
        {
            if (!(spacing > 0) || float.IsInfinity(spacing) || revision < 0 ||
                !Finite(origin)) throw new ArgumentException("Invalid grid");
            SpaceId = id;
            OriginXZ = origin;
            Spacing = spacing;
            Revision = revision;
        }

        public static GridSpec Local(string cityId, Vector2 origin, float spacing, int revision)
        {
            if (string.IsNullOrWhiteSpace(cityId)) throw new ArgumentException(nameof(cityId));
            return new GridSpec("city:" + cityId, origin, spacing, revision);
        }

        internal static bool Finite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y);

        public Vector2 Center(HexCoord cell) => new(
            (float)(OriginXZ.x + Spacing * (cell.q + .5 * cell.r)),
            (float)(OriginXZ.y + Spacing * RowHeight * cell.r));

        public HexCoord Resolve(Vector2 xz)
        {
            if (!Finite(xz)) throw new ArgumentException(nameof(xz));
            double r = ((double)xz.y - OriginXZ.y) / (Spacing * RowHeight);
            double q = ((double)xz.x - OriginXZ.x) / Spacing - r * .5;
            double s = -q - r;
            int Round(double value) => checked((int)Math.Round(value, MidpointRounding.AwayFromZero));
            int a = Round(q), b = Round(r), c = Round(s);
            double x = Math.Abs(a - q), y = Math.Abs(b - r), z = Math.Abs(c - s);
            double limit = Math.Max(x, Math.Max(y, z)) - 1e-6;
            if (x >= limit) a = checked(-b - c);
            else if (y >= limit) b = checked(-a - c);
            return new HexCoord(a, b);
        }

        public static WorldHex WorldAt(Vector2 xz) => new(World.Resolve(xz));

        public LocalHex LocalAt(Vector2 xz)
        {
            if (this == World) throw new InvalidOperationException("Expected a city grid");
            return new LocalHex(Resolve(xz));
        }

        public static Vector3 ToWorld(Vector3 uvh, Vector2 originXZ) =>
            new(uvh.x + originXZ.x, uvh.z, uvh.y + originXZ.y);

        public static Vector3 ToLocalUVH(Vector3 world, Vector2 originXZ) =>
            new(world.x - originXZ.x, world.z - originXZ.y, world.y);
    }

    public sealed class HexFootprint
    {
        private readonly HexCoord[] offsets;
        public string TemplateId { get; }
        public int Rotation { get; }
        public int Count => offsets.Length;

        public HexFootprint(string templateId, IEnumerable<HexCoord> cells, int rotation)
        {
            if (string.IsNullOrWhiteSpace(templateId) || cells == null || (uint)rotation >= 6)
                throw new ArgumentException("Invalid footprint");
            var set = new HashSet<HexCoord>();
            var rotated = new List<HexCoord>();
            foreach (var cell in cells)
            {
                if (!set.Add(cell)) throw new ArgumentException("Duplicate footprint offset");
                rotated.Add(cell.Rotate(rotation));
            }
            if (rotated.Count == 0) throw new ArgumentException("Empty footprint");
            offsets = rotated.ToArray();
            TemplateId = templateId;
            Rotation = rotation;
        }

        public IEnumerable<HexCoord> At(HexCoord anchor)
        {
            foreach (var offset in offsets) yield return anchor + offset;
        }
    }
}
