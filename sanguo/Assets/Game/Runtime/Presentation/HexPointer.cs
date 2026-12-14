using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Presentation
{
    public static class HexPointer
    {
        public static bool Resolve(Ray ray, LocalBattleArena arena, SurfaceNavigator nav,
            out MarchTarget target, out HitKind kind)
        {
            target = default;
            kind = HitKind.None;
            if (ray.direction.y > -.001f) return false;
            var origin = new Vector2(arena.OriginX,arena.OriginZ);
            float Intersect(HeightModel model, float extra)
            {
                float distance = (extra - ray.origin.y) / ray.direction.y;
                float derivative = ray.direction.y - Vector2.Dot(model.slopeUV,
                    new Vector2(ray.direction.x,ray.direction.z));
                if (derivative >= -.001f) return float.PositiveInfinity;
                for (int i=0;i<5;i++)
                {
                    var p = GridSpec.ToLocalUVH(ray.GetPoint(distance),origin);
                    float baseY = arena.World(p.x,p.y).y;
                    distance += (baseY + model.At(p) + extra - p.z)/derivative;
                }
                return distance;
            }

            float nearest = float.PositiveInfinity;
            // Fixed point iteration can jump between the foot and top of a cliff.
            // Take the first crossing of the graded world instead of picking through it.
            float GroundHit()
            {
                float start = Mathf.Max(0, (23.5f-ray.origin.y)/ray.direction.y);
                float end = (-2f-ray.origin.y)/ray.direction.y;
                float Gap(float t)
                {
                    var p = GridSpec.ToLocalUVH(ray.GetPoint(t),origin);
                    return p.z-arena.grid.Elevation(p.x,p.y);
                }
                // A bilinear height cell gives a quadratic gap along the ray. Visit
                // every cell boundary and check interior minima before bisection.
                static float FirstEdge(float coord,float direction)
                {
                    if (Mathf.Abs(direction)<1e-7f) return float.PositiveInfinity;
                    float cell = (coord-1)*.5f;
                    float step = direction>0 ? Mathf.Floor(cell)+1 : Mathf.Ceil(cell)-1;
                    return (step-cell)*2/direction;
                }
                Vector3 startPoint = ray.GetPoint(start);
                float tx = start+FirstEdge(startPoint.x,ray.direction.x);
                float tz = start+FirstEdge(startPoint.z,ray.direction.z);
                float above = start, a = Gap(start);
                if (a<=0) return start;
                while (above < end)
                {
                    float below = Mathf.Min(end,Mathf.Min(tx,tz));
                    float b = Gap(below);
                    if (b>0)
                    {
                        float m = Gap((above+below)*.5f);
                        float curvature = 2*(a+b-2*m);
                        float fraction = curvature>0 ? .5f+(a-b)/(2*curvature) : 0;
                        float minimum = Mathf.Lerp(above,below,fraction);
                        if (fraction<=0 || fraction>=1 || Gap(minimum)>0)
                        {
                            if (below>=tx) tx += 2/Mathf.Abs(ray.direction.x);
                            if (below>=tz) tz += 2/Mathf.Abs(ray.direction.z);
                            above = below;
                            a = b;
                            continue;
                        }
                        below = minimum;
                    }
                    for (int j=0;j<16;j++)
                    {
                        float mid = (above+below)*.5f;
                        if (Gap(mid)>0) above = mid;
                        else below = mid;
                    }
                    return below;
                }
                return float.PositiveInfinity;
            }
            NavigationSurface hit = null;
            foreach (var surface in nav.Map.surfaces)
            {
                float t = surface.role == SurfaceRole.Ground && arena.grid != null
                    ? GroundHit() : Intersect(surface.heightModel,0);
                if (t < 0 || t >= nearest) continue;
                Vector2 p = GridSpec.ToLocalUVH(ray.GetPoint(t),origin);
                if (!NavGeometry.Contains(surface.walkPolygonUV,p)) continue;
                if (surface.role == SurfaceRole.Ground && nav.Map.singleLayer)
                {
                    bool hidden = false;
                    foreach (var obstacle in nav.Map.obstacles)
                        if (obstacle.surfaceIds.Contains("ground") && NavGeometry.Contains(obstacle.polygonUV,p))
                        {
                            hidden = true;
                            break;
                        }
                    if (hidden) continue;
                }
                nearest = t;
                hit = surface;
            }
            if (nav.Map.singleLayer)
            {
                foreach (var obstacle in nav.Map.obstacles)
                {
                    if (obstacle.obstacleId.StartsWith("water:")) continue;
                    bool door = nav.Domain.TrySurface(obstacle.obstacleId + ":passage",out _);
                    bool pier = obstacle.obstacleId.EndsWith(":pier-left") || obstacle.obstacleId.EndsWith(":pier-right");
                    bool blocked = !nav.Domain.TrySurface(obstacle.obstacleId,out var level);
                    float top = door || pier ? 5 : blocked ? (obstacle.obstacleId.EndsWith(":rock") ? 4 : 2.5f) : 0;
                    var model = blocked ? nav.Map.surfaces[0].heightModel : level.heightModel;
                    float roof = Intersect(model,top);
                    if (blocked && roof >= 0 && roof <= nearest &&
                        NavGeometry.Contains(obstacle.polygonUV,GridSpec.ToLocalUVH(ray.GetPoint(roof),origin)))
                    {
                        kind = door || pier ? HitKind.Gatehouse : HitKind.None;
                        return false;
                    }
                    var poly = obstacle.polygonUV;
                    Vector2 dir = new(ray.direction.x,ray.direction.z);
                    Vector2 start = GridSpec.ToLocalUVH(ray.origin,origin);
                    for (int i=0;i<poly.Count;i++)
                    {
                        Vector2 a=poly[i], edge=poly[(i+1)%poly.Count]-a;
                        float divisor=NavGeometry.Cross(dir,edge);
                        if (Mathf.Abs(divisor)<.00001f) continue;
                        float t=NavGeometry.Cross(a-start,edge)/divisor;
                        float u=NavGeometry.Cross(a-start,dir)/divisor;
                        if (t<0 || t>=nearest-.001f || u<0 || u>1) continue;
                        Vector2 q=a+u*edge;
                        float y=ray.GetPoint(t).y-arena.World(q.x,q.y).y;
                        if (y>(door ? 3.5f : .001f) && y<top+model.At(q)-.001f)
                        {
                            kind=door || pier ? HitKind.Gatehouse : HitKind.None;
                            return false;
                        }
                    }
                }
            }
            if (hit == null) return false;
            var impact = ray.GetPoint(nearest);
            Vector2 xz = new(impact.x,impact.z);
            var fine = new MarchTarget(HitKind.Surface,hit.surfaceId,null,xz,0,origin);
            float h = hit.heightModel.At(fine.UVH);
            target = new MarchTarget(HitKind.Surface,hit.surfaceId,null,xz,h,origin);
            kind = HitKind.Surface;
            return nav.IsWalkable(target.UVH,hit.surfaceId) &&
                nav.CanSweep(hit.surfaceId,new Vector3(xz.x-origin.x,xz.y-origin.y,hit.heightModel.At(xz-origin)),target.UVH);
        }
    }
}
