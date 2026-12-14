using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Navigation
{
    // A bounded same-surface body detour. This never queries the world graph,
    // changes passage ownership, or moves a member while planning.
    public static class LocalApproachPlanner
    {
        public static bool TryPlan(SurfaceNavigator nav, PassageCoordinator passages, string memberId, string surfaceId, string profileId, Vector3 start, Vector3 goal, string ignoreOwner, out List<Vector3> points)
        {
            points = null;
            if (Vector2.Distance(start, goal) > 6 || !nav.Domain.TrySurface(surfaceId, out var surface) || !nav.IsWalkable(goal, surfaceId, profileId) || !passages.CanMove(memberId, goal, goal, ignoreOwner))
                return false;
            bool Clear(Vector3 a, Vector3 b) => passages.CanMove(memberId, a, b, ignoreOwner) && nav.CanSweep(surfaceId, a, b, profileId);
            if (Clear(start, goal))
            {
                points = new List<Vector3>
                {
                    start,
                    goal
                };
                return true;
            }

            const float step = .25f;
            var min = Vector2.Min(start, goal) - Vector2.one * 1.5f;
            var max = Vector2.Max(start, goal) + Vector2.one * 1.5f;
            var queue = new Queue<Vector2Int>();
            var parents = new Dictionary<Vector2Int, Vector2Int>();
            var visited = new HashSet<Vector2Int>
            {
                Vector2Int.zero
            };
            queue.Enqueue(Vector2Int.zero);
            Vector3 Point(Vector2Int cell)
            {
                Vector2 uv = (Vector2)start + new Vector2(cell.x, cell.y) * step;
                return new Vector3(uv.x, uv.y, surface.heightModel.At(uv));
            }

            while (queue.Count > 0 && visited.Count <= 1024)
            {
                var cell = queue.Dequeue();
                Vector3 position = Point(cell);
                if (Vector2.Distance(position, goal) <= step * 1.5f && Clear(position, goal))
                {
                    var reverse = new List<Vector3>
                    {
                        goal,
                        position
                    };
                    while (cell != Vector2Int.zero)
                    {
                        cell = parents[cell];
                        reverse.Add(Point(cell));
                    }

                    reverse.Reverse();
                    points = new List<Vector3>
                    {
                        start
                    };
                    int cursor = 0;
                    while (cursor < reverse.Count - 1)
                    {
                        int end = reverse.Count - 1;
                        while (end > cursor + 1 && !Clear(reverse[cursor], reverse[end]))
                            end--;
                        points.Add(reverse[end]);
                        cursor = end;
                    }

                    return true;
                }

                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        if (x == 0 && y == 0)
                            continue;
                        var neighbor = cell + new Vector2Int(x, y);
                        if (visited.Contains(neighbor))
                            continue;
                        Vector3 candidate = Point(neighbor);
                        if (candidate.x < min.x || candidate.y < min.y || candidate.x > max.x || candidate.y > max.y || !Clear(position, candidate))
                            continue;
                        visited.Add(neighbor);
                        parents.Add(neighbor, cell);
                        queue.Enqueue(neighbor);
                    }
            }

            return false;
        }
    }
}
