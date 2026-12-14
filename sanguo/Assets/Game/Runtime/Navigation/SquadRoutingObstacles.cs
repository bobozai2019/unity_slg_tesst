using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Navigation
{
    // One immutable traffic snapshot per regiment query. Soldiers never query
    // this planner; their owner chooses one shared route around other armies.
    public sealed class SquadRoutingObstacles
    {
        private readonly List<(Vector3 position, float radius)> bodies;
        internal IReadOnlyList<(Vector3 position, float radius)> Bodies => bodies;
        internal SquadRoutingObstacles RoutingObstacles { get; }
        private readonly float maximumRadius;
        private const float CellSize = 2;
        private readonly Dictionary<Vector2Int, List<int>> cells;
        internal SquadRoutingObstacles(List<(Vector3 position, float radius)> bodies, List<(Vector3 position, float radius)> stationary = null)
        {
            this.bodies = bodies;
            RoutingObstacles = stationary == null ? this : new SquadRoutingObstacles(stationary);
            foreach (var body in bodies)
                maximumRadius = Mathf.Max(maximumRadius, body.radius);
            if (bodies.Count < 32)
                return;
            cells = new Dictionary<Vector2Int, List<int>>();
            for (int i = 0; i < bodies.Count; i++)
            {
                Vector3 point = bodies[i].position;
                var cell = new Vector2Int(Mathf.FloorToInt(point.x / CellSize), Mathf.FloorToInt(point.y / CellSize));
                if (!cells.TryGetValue(cell, out var bucket))
                    cells.Add(cell, bucket = new List<int>());
                bucket.Add(i);
            }
        }

        internal SquadRoutingObstacles NearRoute(Sanguo.Data.PathResult path,float radius)
        {
            var selected=new List<(Vector3 position,float radius)>();
            foreach(var body in bodies)
                for(int i=1;i<path.waypoints.Count;i++)
                {
                    if(NavGeometry.PointSegmentDistance(body.position,path.waypoints[i-1].uvh,
                        path.waypoints[i].uvh)>body.radius+radius+2) continue;
                    selected.Add(body);
                    break;
                }
            return selected.Count==bodies.Count ? this : new SquadRoutingObstacles(selected);
        }

        public bool CanSweep(Vector3 from, Vector3 to, float radius)
        {
            Rect bounds = NavGeometry.SweepBounds(from, to, radius + maximumRadius + .005f);
            Vector2 delta = (Vector2)to - (Vector2)from;
            float squaredLength = delta.sqrMagnitude;
            int minX = Mathf.FloorToInt(bounds.xMin / CellSize), maxX = Mathf.FloorToInt(bounds.xMax / CellSize);
            int minY = Mathf.FloorToInt(bounds.yMin / CellSize), maxY = Mathf.FloorToInt(bounds.yMax / CellSize);
            // Query-local immutable positions make this broad phase independent
            // of soldier updates. Retain the full scan for long sweeps and small
            // snapshots; the exact height and distance checks stay identical.
            if (cells == null || (long)(maxX - minX + 1) * (maxY - minY + 1) > bodies.Count)
            {
                foreach (var body in bodies)
                    if (Blocks(body))
                        return false;
            }
            else
            {
                for (int x = minX; x <= maxX; x++)
                    for (int y = minY; y <= maxY; y++)
                        if (cells.TryGetValue(new Vector2Int(x, y), out var bucket))
                            foreach (int index in bucket)
                                if (Blocks(bodies[index]))
                                    return false;
            }

            return true;

            bool Blocks((Vector3 position, float radius) body)
            {
                Vector3 point = body.position;
                if (point.x < bounds.xMin || point.x > bounds.xMax || point.y < bounds.yMin || point.y > bounds.yMax)
                    return false;
                float t = squaredLength > 0 ? Mathf.Clamp01(Vector2.Dot((Vector2)point - (Vector2)from, delta) / squaredLength) : 0;
                if (Mathf.Abs(point.z - Mathf.Lerp(from.z, to.z, t)) > .5f)
                    return false;
                if (Vector2.Distance(point, (Vector2)from + delta * t) < radius + body.radius + .005f)
                    return true;
                return false;
            }
        }
    }
}
