using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Experimental.AI;

namespace Sanguo.Navigation
{
#pragma warning disable CS0618 // Unity 6000.4 exposes configurable native query capacity through this API only.
    // A larger query against the same Unity NavMesh, not a separate search backend.
    // The high-level CalculatePath query can exhaust its internal node pool on
    // a connected large world and report PathPartial. Never submit a partial corridor.
    public static class UnityExpandedPathQuery
    {
        public static long CompletedSearches { get; private set; }

        public static Vector3[] FindComplete(Vector3 start, Vector3 goal, NavMeshQueryFilter filter, out string detail)
        {
            detail = "no complete native corridor";
            var rates = new float[32];
            for (int i = 0; i < rates.Length; i++) rates[i] = filter.GetAreaCost(i);
            using var costs = new NativeArray<float>(rates, Allocator.TempJob);
            foreach (int capacity in new[] { 8192, 32768, 65535 })
            {
                using var query = new NavMeshQuery(NavMeshWorld.GetDefaultWorld(), Allocator.TempJob, capacity);
                var from = query.MapLocation(start, Vector3.one * .05f, filter.agentTypeID, filter.areaMask);
                var to = query.MapLocation(goal, Vector3.one * .05f, filter.agentTypeID, filter.areaMask);
                PathQueryStatus status = query.BeginFindPath(from, to, filter.areaMask, costs);
                if ((status & PathQueryStatus.Failure) != 0) { detail = status.ToString(); return null; }
                int total = 0;
                while ((status & PathQueryStatus.InProgress) != 0 && total < 1000000)
                {
                    status = query.UpdateFindPath(10000, out int performed);
                    total += performed;
                }
                if ((status & PathQueryStatus.InProgress) != 0) { detail = "native query iteration limit"; return null; }
                if ((status & PathQueryStatus.Failure) != 0) { detail = status.ToString(); return null; }
                PathQueryStatus end = query.EndFindPath(out int count);
                detail = end + "; node capacity=" + capacity;
                if ((end & PathQueryStatus.OutOfNodes) != 0) continue;
                if ((end & (PathQueryStatus.Failure | PathQueryStatus.PartialResult)) != 0 || count <= 0) return null;
                using var polygons = new NativeArray<PolygonId>(count, Allocator.TempJob);
                if (query.GetPathResult(new NativeSlice<PolygonId>(polygons)) != count)
                { detail = "incomplete native polygon corridor"; return null; }
                // Consecutive portal midpoints remain within the convex polygons
                // selected by Unity. Preserve 3D link endpoints for stairs/gates;
                // the existing annotation and exact regiment sweeps still validate them.
                var points = new List<Vector3>(count + 1) { start };
                for (int i = 1; i < count; i++)
                {
                    if (!query.GetPortalPoints(polygons[i - 1], polygons[i], out Vector3 left, out Vector3 right))
                    { detail = "native corridor has a missing portal"; return null; }
                    Vector3 point = (left + right) * .5f;
                    if ((points[points.Count - 1] - point).sqrMagnitude > .000001f) points.Add(point);
                }
                if ((points[points.Count - 1] - goal).sqrMagnitude > .000001f) points.Add(goal);
                CompletedSearches++;
                return points.ToArray();
            }
            return null;
        }
    }
#pragma warning restore CS0618
}
