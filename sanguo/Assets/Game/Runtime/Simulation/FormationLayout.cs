using System;
using UnityEngine;

namespace Sanguo.Simulation
{
    // Row zero is the front. The anchor is the centroid of all occupied slots,
    // including incomplete final rows; casualties keep their existing slot IDs.
    public sealed class FormationLayout
    {
        public int Count { get; }
        public int Columns { get; }
        public float Spacing { get; }
        public float MaximumRadius { get; }

        private readonly Vector2[] local;
        public FormationLayout(int count = 36, int columns = 6, float spacing = .64f)
        {
            if (count < 1 || count > 256 || columns < 1 || columns > count || !float.IsFinite(spacing) || spacing <= 0)
                throw new ArgumentException("Invalid formation dimensions");
            Count = count;
            Columns = columns;
            Spacing = spacing;
            local = new Vector2[count];
            float meanRow = 0;
            for (int i = 0; i < count; i++)
                meanRow += i / columns;
            meanRow /= count;
            for (int i = 0; i < count; i++)
            {
                int row = i / columns, rowCount = Mathf.Min(columns, count - row * columns);
                local[i] = new Vector2((i % columns - (rowCount - 1) * .5f) * spacing, (meanRow - row) * spacing);
                MaximumRadius = Mathf.Max(MaximumRadius, local[i].magnitude);
            }
        }

        public Vector2 Offset(int slot, Vector2 heading)
        {
            if (slot < 0 || slot >= Count)
                throw new ArgumentOutOfRangeException(nameof(slot));
            return OffsetNormalized(slot, NormalizeHeading(heading));
        }

        internal Vector2 OffsetNormalized(int slot, Vector2 heading)
        {
            return new Vector2(heading.y, -heading.x) * local[slot].x + heading * local[slot].y;
        }

        public static Vector2 NormalizeHeading(Vector2 value)
        {
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || value.sqrMagnitude < .000001f || !float.IsFinite(value.sqrMagnitude))
                throw new ArgumentException("Heading must be finite and nonzero");
            return value.normalized;
        }
    }
}
