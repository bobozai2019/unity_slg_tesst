using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    // Simulation ownership, independent of views and camera LOD. Request order is fixed-tick FIFO.
    public sealed class PassageCoordinator
    {
        private sealed class Passage
        {
            public string owner;
            public bool completing;
            public readonly List<string> waiting = new();
            public readonly HashSet<string> members = new();
        }

        private readonly Dictionary<string, Passage> passages = new();
        private readonly Dictionary<string, (MemberState member, float radius)> bodies = new();
        private readonly Dictionary<string, string> memberOwners = new();
        private readonly Dictionary<string, PathResult> routes = new();
        private Dictionary<string, BodyGroup> movementGroups;
        private string movingOwner;

        // The local arena has a fixed 64 x 64 ground. Buckets store live references.
        // Expand the query by the entire movement budget of an earlier body this tick.
        private int[] heads, links;
        private (MemberState member, float radius)[] entries;
        private float paddingThisTick;
        private static int Cell(float coordinate) => Mathf.Clamp(Mathf.FloorToInt(coordinate / 4), 0, 15);

        internal void BeginLocalMovement(float travelBudget)
        {
            if (bodies.Count < 16) return;
            heads ??= new int[256];
            if (entries == null || entries.Length < bodies.Count)
            {
                entries = new (MemberState, float)[bodies.Count];
                links = new int[bodies.Count];
            }
            System.Array.Fill(heads, -1);
            int index = 0;
            float maxRadius = 0;
            foreach (var item in bodies.Values)
            {
                Vector3 p = item.member.positionUVH;
                int cell = Cell(p.x) + Cell(p.y) * 16;
                entries[index] = item;
                links[index] = heads[cell];
                heads[cell] = index++;
                maxRadius = Mathf.Max(maxRadius, item.radius);
            }
            paddingThisTick = travelBudget + maxRadius + .006f;
        }

        private sealed class BodyGroup
        {
            public readonly List<(MemberState member, float radius)> members = new();
            public Vector2 min, max;
            public float radius;

            public void UpdateBounds()
            {
                min = max = members[0].member.positionUVH;
                foreach (var body in members)
                {
                    min = Vector2.Min(min, body.member.positionUVH);
                    max = Vector2.Max(max, body.member.positionUVH);
                    radius = Mathf.Max(radius, body.radius);
                }
            }
        }

        // During the ordered movement phase only the active regiment moves.
        // Its own feet stay live, and its bounds are refreshed before the
        // next regiment can use them to reject a group.
        internal void BeginMovementPhase()
        {
            if (bodies.Count < 128)
                return;
            var groups = new Dictionary<string, BodyGroup>();
            foreach (var entry in bodies)
            {
                string owner = memberOwners[entry.Key];
                if (owner == null)
                    return;
                if (!groups.TryGetValue(owner, out var group))
                    groups.Add(owner, group = new BodyGroup());
                group.members.Add(entry.Value);
            }
            foreach (var group in groups.Values)
                group.UpdateBounds();
            movementGroups = groups;
        }

        internal void BeginRegimentMovement(string owner) => movingOwner = owner;

        internal void EndRegimentMovement()
        {
            if (movingOwner != null && movementGroups != null && movementGroups.TryGetValue(movingOwner, out var group))
                group.UpdateBounds();
            movingOwner = null;
        }

        internal void EndMovementPhase()
        {
            paddingThisTick = 0;
            movementGroups = null;
            movingOwner = null;
        }

        internal bool HasReservations
        {
            get
            {
                foreach (var p in passages.Values)
                    if (p.owner!=null || p.waiting.Count>0 || p.members.Count>0) return true;
                return false;
            }
        }

        public int RegisteredBodyCount => bodies.Count;

        public void Register(MemberState member, float radius, string ownerId)
        {
            movementGroups = null;
            bodies[member.memberId] = (member, radius);
            memberOwners[member.memberId] = ownerId;
        }

        public void UpdateRoute(string memberId, PathResult route) => routes[memberId] = route;
        public SquadRoutingObstacles CaptureOtherSquads(string ownerId)
        {
            var snapshot = new List<(Vector3 position, float radius)>();
            var stationary = new List<(Vector3 position, float radius)>();
            foreach (var body in bodies)
                if (memberOwners[body.Key] != ownerId && body.Value.member.localState != SquadStatus.Dead)
                {
                    var pose = (body.Value.member.positionUVH, body.Value.radius);
                    snapshot.Add(pose);
                    if (!routes.TryGetValue(body.Key, out var route) || route == null) stationary.Add(pose);
                }
            return new SquadRoutingObstacles(snapshot, stationary);
        }

        public void Unregister(string memberId)
        {
            movementGroups = null;
            bodies.Remove(memberId);
            memberOwners.Remove(memberId);
            routes.Remove(memberId);
        }

        public bool ClearsOwnerRoute(string passageId, string memberId, Vector3 candidate)
        {
            string owner = Owner(passageId);
            foreach (var pair in bodies)
            {
                if (pair.Key == memberId || memberOwners[pair.Key] != owner || !routes.TryGetValue(pair.Key, out PathResult route) || route == null)
                    continue;
                for (int i = 1; i < route.waypoints.Count; i++)
                {
                    Vector3 a = route.waypoints[i - 1].uvh, b = route.waypoints[i].uvh;
                    if (Mathf.Abs(a.z - candidate.z) > 0.5f && Mathf.Abs(b.z - candidate.z) > 0.5f)
                        continue;
                    if (NavGeometry.PointSegmentDistance(candidate, a, b) < bodies[memberId].radius + pair.Value.radius + 0.02f)
                        return false;
                }
            }

            return true;
        }

        // Check the whole displacement, including portal-adjacent bodies on different surfaces.
        public bool CanMove(string memberId, Vector3 from, Vector3 to, string ignoreOwnerId = null, bool movingBodiesOnly = false)
        {
            if (!bodies.TryGetValue(memberId, out var body))
                return true;
            Vector2 start = from;
            Vector2 delta = (Vector2)to - start;
            Vector2 end = start + delta;
            Vector2 min = Vector2.Min(start, end);
            Vector2 max = Vector2.Max(start, end);
            float lengthSquared = delta.sqrMagnitude;
            if (paddingThisTick > 0)
            {
                float pad = paddingThisTick + body.radius;
                int x0 = Cell(min.x - pad), x1 = Cell(max.x + pad);
                int y0 = Cell(min.y - pad), y1 = Cell(max.y + pad);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        for (int i = heads[y * 16 + x]; i >= 0; i = links[i])
                            if (Blocks(entries[i])) return false;
            }
            else if (movementGroups != null && movingOwner != null)
            {
                foreach (var entry in movementGroups)
                {
                    if (ignoreOwnerId != null && entry.Key == ignoreOwnerId)
                        continue;
                    var group = entry.Value;
                    float padding = body.radius + group.radius + .005f + NavGeometry.Epsilon;
                    if (entry.Key != movingOwner &&
                        (min.x - group.max.x > padding || group.min.x - max.x > padding ||
                         min.y - group.max.y > padding || group.min.y - max.y > padding))
                        continue;
                    foreach (var other in group.members)
                        if (Blocks(other))
                            return false;
                }
            }
            else
            {
                foreach (var other in bodies.Values)
                    if (Blocks(other))
                        return false;
            }

            return true;

            bool Blocks((MemberState member, float radius) other)
            {
                if (other.member.memberId == memberId || other.member.localState == SquadStatus.Dead)
                    return false;
                if (movingBodiesOnly && (other.member.localState == SquadStatus.Idle || other.member.localState == SquadStatus.Attacking))
                    return false;
                Vector3 point = other.member.positionUVH;
                float clearance = body.radius + other.radius + 0.005f;
                // The axis gaps only reject bodies outside the whole sweep.
                // Reconstruct the end as in the distance test and keep a
                // small margin so contacts at the boundary take the exact path.
                float broadClearance = clearance + NavGeometry.Epsilon;
                if (min.x - point.x > broadClearance || point.x - max.x > broadClearance ||
                    min.y - point.y > broadClearance || point.y - max.y > broadClearance)
                    return false;
                if (ignoreOwnerId != null && memberOwners[other.member.memberId] == ignoreOwnerId)
                    return false;
                float t = lengthSquared > 0 ? Mathf.Clamp01(Vector2.Dot((Vector2)point - start, delta) / lengthSquared) : 0;
                float height = Mathf.Lerp(from.z, to.z, t);
                if (other.member.surfaceId != body.member.surfaceId && Mathf.Abs(point.z - height) > 0.5f)
                    return false;
                return Vector2.Distance(point, start + delta * t) < clearance;
            }
        }

        public bool TryAcquire(string passageId, string ownerId)
        {
            if (!passages.TryGetValue(passageId, out Passage passage))
                passages.Add(passageId, passage = new Passage());
            if (passage.owner == ownerId)
                return !passage.completing;
            if (!passage.waiting.Contains(ownerId))
                passage.waiting.Add(ownerId);
            if (passage.owner != null || passage.waiting[0] != ownerId)
                return false;
            passage.waiting.RemoveAt(0);
            passage.owner = ownerId;
            passage.completing = false;
            return true;
        }

        // Request a complete narrow route before feeding a formation into it.
        // No partial ownership: opposing groups cannot each hold one seam while
        // waiting for the other. Enqueue all keys in the same fixed-tick call.
        public bool TryAcquireRoute(IEnumerable<string> passageIds, string ownerId)
        {
            var requested = new List<Passage>();
            foreach (string id in passageIds)
            {
                if (!passages.TryGetValue(id, out Passage passage))
                    passages.Add(id, passage = new Passage());
                if (requested.Contains(passage))
                    continue;
                requested.Add(passage);
                if (passage.owner != ownerId && !passage.waiting.Contains(ownerId))
                    passage.waiting.Add(ownerId);
            }

            foreach (var passage in requested)
                if (passage.owner != ownerId && (passage.owner != null || passage.waiting[0] != ownerId) || passage.owner == ownerId && passage.completing)
                    return false;
            foreach (var passage in requested)
            {
                passage.waiting.Remove(ownerId);
                passage.owner = ownerId;
                passage.completing = false;
            }

            return true;
        }

        public bool EnterMember(string passageId, string ownerId, string memberId)
        {
            if (!passages.TryGetValue(passageId, out Passage passage) || passage.owner != ownerId || passage.completing)
                return false;
            passage.members.Add(memberId);
            return true;
        }

        public void LeaveMember(string passageId, string memberId)
        {
            if (!passages.TryGetValue(passageId, out Passage passage))
                return;
            passage.members.Remove(memberId);
            ReleaseIfEmpty(passage);
        }

        public void CompleteOwner(string passageId, string ownerId)
        {
            if (!passages.TryGetValue(passageId, out Passage passage) || passage.owner != ownerId)
                return;
            passage.completing = true;
            ReleaseIfEmpty(passage);
        }

        public void CancelOwner(string ownerId)
        {
            CancelOwnerExcept(ownerId, null);
        }

        public void WithdrawWaiting(string ownerId)
        {
            foreach (var passage in passages.Values)
                passage.waiting.Remove(ownerId);
        }

        public void CancelOwnerExcept(string ownerId, ISet<string> retainedPassages)
        {
            foreach (var pair in passages)
            {
                var passage = pair.Value;
                passage.waiting.Remove(ownerId);
                if (passage.owner == ownerId && (retainedPassages == null || !retainedPassages.Contains(pair.Key)))
                {
                    passage.completing = true;
                    ReleaseIfEmpty(passage);
                }
            }
        }

        public void RemoveDeadMember(string memberId)
        {
            foreach (Passage passage in passages.Values)
            {
                passage.members.Remove(memberId);
                ReleaseIfEmpty(passage);
            }
        }

        public string Owner(string passageId) => passages.TryGetValue(passageId, out Passage passage) ? passage.owner : null;
        public int Occupancy(string passageId) => passages.TryGetValue(passageId, out Passage passage) ? passage.members.Count : 0;
        public int WaitingCount(string passageId) => passages.TryGetValue(passageId, out Passage passage) ? passage.waiting.Count : 0;
        private static void ReleaseIfEmpty(Passage passage)
        {
            if (!passage.completing || passage.members.Count != 0)
                return;
            passage.owner = null;
            passage.completing = false;
        }
    }
}
