using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Simulation
{
    // Reservations belong to whole regiments, not visible members. Exact swept
    // geometry avoids trapping an adjacent body behind a coarse occupied cell.
    internal sealed class RegimentRouteLease
    {
        private sealed class Broker
        {
            public long ticket;
            public readonly List<RegimentRouteLease> leases = new();
        }
        internal struct Piece
        {
            public Vector3 from, to;
            public string surface;
            public float until;
        }
        private static readonly ConditionalWeakTable<PassageCoordinator, Broker> brokers = new();
        private readonly Broker broker;
        private readonly SurfaceNavigator nav;
        private readonly NavigationAgentProfile profile;
        private readonly NavigationAgentProfile passingProfile;
        private List<Piece> pieces = new();
        private Piece occupied;
        private int released;
        private float distance, retry;
        private long ticket;
        private bool acquired, holding, intent;

        public RegimentRouteLease(SurfaceNavigator nav, PassageCoordinator coordinator, string owner, string profileId)
        {
            this.nav = nav;
            profile = new NavigationAgentProfile { profileId = profileId, radius = RegimentBodyMotor.Radius };
            passingProfile = new NavigationAgentProfile { profileId = profileId, radius = RegimentBodyMotor.Radius + .51f };
            broker = brokers.GetValue(coordinator, _ => new Broker());
            broker.leases.Add(this);
        }

        internal bool Reserved => intent && released < pieces.Count;

        private PathResult openLeg, otherOpenLeg;

        public void Assign(PathResult route, Vector3 current, string surface, bool localRepeat = false)
        {
            // Only cache empty reservations for unchanged static ground paths.
            // Hold clears the old lease. A fresh ticket is still issued each time.
            if (localRepeat && (route == openLeg || route == otherOpenLeg) && nav.NavRevision == route.navRevision)
            {
                Hold(current, surface);
                intent = acquired = true;
                holding = false;
                ticket = ++broker.ticket;
                return;
            }
            var observer = nav.QueryTimingObserver;
            long started = observer != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            long certificateTicks = 0, sideTicks = 0;
            bool Certified(string id, Vector2 from, Vector2 to)
            {
                long time = observer != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                bool result = nav.Domain.CanSweepWithinSurface(id, from, to, passingProfile);
                if (observer != null) certificateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - time;
                return result;
            }
            using var geometry = nav.BeginGeometryQueries();
            var prepared = new List<Piece>();
            float traveled = 0;
            for (int segment = 1; segment < route.waypoints.Count; segment++)
            {
                var from = route.waypoints[segment - 1]; var to = route.waypoints[segment];
                if (from.surfaceId != to.surfaceId) continue;
                float length = Vector3.Distance(from.uvh, to.uvh);
                if (length < .00001f) continue;
                // This larger capsule contains both sideways half-lane sweeps
                // at every point. Certify only the named surface, so adjacent
                // portal support cannot hide a narrow centre lane.
                if (Certified(from.surfaceId, from.uvh, to.uvh))
                {
                    traveled += length;
                    continue;
                }
                Vector2 direction = ((Vector2)(to.uvh - from.uvh)).normalized;
                Vector2 side = new(-direction.y, direction.x);
                int steps = Math.Max(1, Mathf.CeilToInt(length / .25f));
                for (int step = 0; step <= steps; step++)
                {
                    Vector3 point = Vector3.Lerp(from.uvh, to.uvh, (float)step / steps);
                    // A segment may end at a narrow portal while most samples
                    // remain in open ground. Certify those local disks too.
                    if (Certified(from.surfaceId, point, point)) continue;
                    bool Sweep(float offset)
                    {
                        long time = observer != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                        bool result = nav.Domain.CanSweep(from.surfaceId, point, (Vector2)point + side * offset, profile);
                        if (observer != null) sideTicks += System.Diagnostics.Stopwatch.GetTimestamp() - time;
                        return result;
                    }
                    // Either a full-offset lane or two half-offset lanes allow passing.
                    if (Sweep(.505f) && Sweep(-.505f) || Sweep(1.01f) || Sweep(-1.01f)) continue;
                    Vector3 end = Vector3.Lerp(from.uvh, to.uvh, (float)Math.Min(step + 1, steps) / steps);
                    prepared.Add(new Piece { from = point, to = end, surface = from.surfaceId,
                        until = traveled + length * Math.Min(step + 1, steps) / steps + .75f });
                }
                traveled += length;
            }
            if (observer != null)
            {
                observer("regiment-width", (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                observer("regiment-certificate", certificateTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                observer("regiment-side-sweep", sideTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            started = observer != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Hold(current, surface);
            if (localRepeat && prepared.Count == 0)
            {
                otherOpenLeg = openLeg;
                openLeg = route;
            }
            pieces = prepared; intent = true; ticket = ++broker.ticket;
            TryAcquire(0);
            retry = .1f;
            if (observer != null)
                observer("regiment-acquire", (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }

        public bool TryAcquire(float seconds)
        {
            if (acquired) return true;
            retry -= seconds;
            if (retry > 0) return false;
            retry = .1f;
            bool occupant = BlocksWaitingExit();
            foreach (var other in broker.leases)
            {
                if (ReferenceEquals(other, this)) continue;
                if (other.holding && Conflicts(other.occupied)) return false;
                if (other.acquired && Conflicts(other)) return false;
                if (other.intent && !other.acquired)
                {
                    bool otherOccupant = other.BlocksWaitingExit();
                    if ((otherOccupant && !occupant || otherOccupant == occupant && other.ticket < ticket) && Conflicts(other))
                        return false;
                }
            }
            acquired = true; holding = false;
            return true;
        }

        // An occupant can leave before queued routes that its current body blocks;
        // existing owners are never preempted, and physical CanMove still applies.
        private bool BlocksWaitingExit()
        {
            if (!holding) return false;
            foreach (var other in broker.leases)
                if (!ReferenceEquals(other, this) && other.intent && !other.acquired && other.Conflicts(occupied)) return true;
            return false;
        }

        private bool Conflicts(Piece other)
        {
            for (int i = released; i < pieces.Count; i++) if (Intersects(pieces[i], other)) return true;
            return false;
        }
        private bool Conflicts(RegimentRouteLease other)
        {
            for (int i = released; i < pieces.Count; i++)
                for (int j = other.released; j < other.pieces.Count; j++)
                    if (Intersects(pieces[i], other.pieces[j])) return true;
            return false;
        }
        internal static bool Intersects(Piece a, Piece b)
        {
            const float clearance = 1.005f;
            if (a.surface != b.surface && (Mathf.Min(a.from.z, a.to.z) - Mathf.Max(b.from.z, b.to.z) > .5f ||
                Mathf.Min(b.from.z, b.to.z) - Mathf.Max(a.from.z, a.to.z) > .5f)) return false;
            if (Mathf.Min(a.from.x, a.to.x) - Mathf.Max(b.from.x, b.to.x) > clearance ||
                Mathf.Min(b.from.x, b.to.x) - Mathf.Max(a.from.x, a.to.x) > clearance ||
                Mathf.Min(a.from.y, a.to.y) - Mathf.Max(b.from.y, b.to.y) > clearance ||
                Mathf.Min(b.from.y, b.to.y) - Mathf.Max(a.from.y, a.to.y) > clearance) return false;
            if (a.surface == b.surface)
                return NavGeometry.Intersection(a.from, a.to, b.from, b.to, out _) ||
                    NavGeometry.PointSegmentDistance(a.from, b.from, b.to) < clearance ||
                    NavGeometry.PointSegmentDistance(a.to, b.from, b.to) < clearance ||
                    NavGeometry.PointSegmentDistance(b.from, a.from, a.to) < clearance ||
                    NavGeometry.PointSegmentDistance(b.to, a.from, a.to) < clearance;
            // Clip the(t,u) parameter square by |heightA(t)-heightB(u)|<=.5.
            // Minimize XY distance only over those physically compatible pairs.
            Vector3 da3 = a.to - a.from, db3 = b.to - b.from;
            Vector2 origin = a.from - b.from, da = da3, db = db3;
            float z = a.from.z - b.from.z;
            float det = da.x * db.y - da.y * db.x;
            if (Mathf.Abs(det) > .00000001f)
            {
                Vector2 delta = -origin;
                float t = (delta.x * db.y - delta.y * db.x) / det;
                float u = (delta.x * da.y - delta.y * da.x) / det;
                if (t >= 0 && t <= 1 && u >= 0 && u <= 1 && Mathf.Abs(z + da3.z * t - db3.z * u) <= .5f) return true;
            }
            Span<Vector2> polygon = stackalloc Vector2[8];
            Span<Vector2> buffer = stackalloc Vector2[8];
            polygon[0] = Vector2.zero; polygon[1] = Vector2.right;
            polygon[2] = Vector2.one; polygon[3] = Vector2.up;
            Vector2 slope = new(da3.z, -db3.z);
            int count = ClipHeight(polygon, 4, buffer, z, slope);
            count = ClipHeight(buffer, count, polygon, -z, -slope);
            for (int i = 0; i < count; i++)
            {
                var p = polygon[i]; var q = polygon[(i + 1) % count];
                Vector2 from = origin + da * p.x - db * p.y;
                Vector2 to = origin + da * q.x - db * q.y;
                if (NavGeometry.PointSegmentDistance(Vector2.zero, from, to) < clearance) return true;
            }
            return false;
        }
        private static int ClipHeight(Span<Vector2> input, int count, Span<Vector2> output, float constant, Vector2 slope)
        {
            if (count == 0) return 0;
            int written = 0;
            Vector2 previous = input[count - 1];
            float previousValue = constant + Vector2.Dot(slope, previous);
            for (int i = 0; i < count; i++)
            {
                Vector2 current = input[i]; float value = constant + Vector2.Dot(slope, current);
                if ((previousValue <= .5f) != (value <= .5f))
                    output[written++] = Vector2.Lerp(previous, current, (.5f - previousValue) / (value - previousValue));
                if (value <= .5f) output[written++] = current;
                previous = current; previousValue = value;
            }
            return written;
        }
        public void Advance(float moved)
        {
            distance += moved;
            while (released < pieces.Count && pieces[released].until < distance) released++;
        }
        public void Hold(Vector3 point, string surface)
        {
            pieces.Clear(); released = 0; distance = 0; retry = 0;
            acquired = false; intent = false; holding = true;
            occupied = new Piece { from = point, to = point, surface = surface };
        }
        public void Remove()
        {
            pieces.Clear(); broker.leases.Remove(this); acquired = false; holding = false; intent = false;
        }
    }
}
