#if UNITY_EDITOR || SANGUO_GM
using System.Collections.Generic;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed partial class PlayerCity
    {
        internal Transform GMHome => city;
        internal CityLayoutV2 GMLayout => home?.State?.layout;
    }

    public sealed partial class GMManager
    {
        private Camera overlayView;
        private readonly List<Vector3> walkSamples = new();
        private SurfaceNavigator sampledNavigator;
        private Vector2Int sampleCenter;
        private int sampledRevision;
        private static readonly Color GridInk = new(.4f, 1, .93f, .56f);
        private static readonly Color PathInk = new(1, .76f, .16f);

        private Vector2 Project(Vector3 world)
        {
            Vector3 point = overlayView.WorldToScreenPoint(world);
            return new Vector2(point.x, Screen.height - point.y);
        }

        private void Stroke(Vector3 a, Vector3 b, Color color, float width = 1)
        {
            Vector2 from = Project(a), to = Project(b);
            if (Mathf.Max(from.x, to.x) < 0 || Mathf.Min(from.x, to.x) > Screen.width ||
                Mathf.Max(from.y, to.y) < 0 || Mathf.Min(from.y, to.y) > Screen.height) return;
            Vector2 delta = to - from;
            var previous = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            Fill(new Rect(from.x, from.y - width * .5f, delta.magnitude, width), color);
            GUI.matrix = previous;
        }

        private void Dot(Vector3 p, Color color, float size)
        {
            Vector2 point = Project(p);
            if (point.x < 0 || point.x > Screen.width || point.y < 0 || point.y > Screen.height) return;
            Fill(new Rect(point.x - size / 2, point.y - size / 2, size, size), color, size / 2);
        }

        private static Vector2 Radial(float angle, float radius)
        {
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        }

        private void Hex(GridSpec grid, HexCoord cell, Transform home, Color color, bool whole)
        {
            Vector2 center = grid.Center(cell);
            Vector3 Point(int corner)
            {
                Vector2 p = center + Radial((corner * 60 + 30) * Mathf.Deg2Rad, grid.Spacing / Mathf.Sqrt(3));
                return home ? home.TransformPoint(new Vector3(p.x, .01f, p.y)) : OnTerrain(p.x, p.y);
            }
            Vector3 previous = Point(0);
            for (int i = 1; i <= (whole ? 6 : 3); i++)
            {
                var next = Point(i);
                Stroke(previous, next, color, whole ? 1.8f : 1);
                previous = next;
            }
        }

        private Vector3 OnTerrain(float x, float z)
        {
            var arena = gmCity.FrontierArena;
            return arena == null || arena.grid == null ? new Vector3(x, 0, z) :
                arena.World(x - arena.OriginX, z - arena.OriginZ);
        }

        private void DrawTerrain(Vector3 focus)
        {
            if (Overlay("map.grid"))
            {
                // Bound per-frame work even at the full-world zoom.
                var center = GridSpec.World.Resolve(new Vector2(focus.x, focus.z));
                foreach (var cell in center.Disk(13))
                    Hex(GridSpec.World, cell, null, GridInk, center.Distance(cell) == 13);
            }
            if (!Overlay("map.tiles") || gmWorld.DebugTiles == null) return;
            foreach (var tile in gmWorld.DebugTiles)
            {
                var r = tile.bounds;
                float range = overlayView.orthographicSize * 2 + 12;
                if (focus.x < r.xMin - range || focus.x > r.xMax + range ||
                    focus.z < r.yMin - range || focus.z > r.yMax + range) continue;
                Vector3 a = OnTerrain(r.xMin, r.yMin), b = OnTerrain(r.xMax, r.yMin);
                Vector3 c = OnTerrain(r.xMax, r.yMax), d = OnTerrain(r.xMin, r.yMax);
                Stroke(a, b, PathInk, 2);
                Stroke(b, c, PathInk, 2);
                Stroke(c, d, PathInk, 2);
                Stroke(d, a, PathInk, 2);
            }
        }

        private void DrawCityGrid()
        {
            var layout = gmCity.GMLayout;
            if (layout == null || !gmCity.GMHome) return;
            if (Overlay("city.hex"))
                foreach (var cell in new HexCoord().Disk(layout.innerRadius))
                    Hex(HexHomeLayout.Grid, cell, gmCity.GMHome, GridInk, cell.Radius == layout.innerRadius);
            if (Overlay("city.footprint"))
                foreach (var building in layout.buildings)
                    foreach (var cell in HexHomeLayout.Cells(building))
                        Hex(HexHomeLayout.Grid, cell, gmCity.GMHome, PathInk, true);
        }

        private void DrawSamples(SurfaceNavigator nav, LocalBattleArena arena, Vector3 focus)
        {
            // Query local walkable endpoints only. Never trigger route generation or register global nav data.
            var center = new Vector2Int(Mathf.RoundToInt(focus.x) - arena.OriginX,
                Mathf.RoundToInt(focus.z) - arena.OriginZ);
            if (sampledNavigator != nav || sampledRevision != nav.NavRevision || sampleCenter != center)
            {
                sampledNavigator = nav;
                sampledRevision = nav.NavRevision;
                sampleCenter = center;
                walkSamples.Clear();
                for (int z = center.y - 12; z <= center.y + 12; z++)
                for (int x = center.x - 12; x <= center.x + 12; x++)
                {
                    Vector3 p = new(x, z, 0);
                    if (nav.IsWalkable(p, "ground")) walkSamples.Add(arena.World(p));
                }
            }
            foreach (var point in walkSamples) Dot(point, GridInk, 4);
        }

        private void DrawOverlays()
        {
            if (!Overlay("nav.mesh")) sampledNavigator = null;
            if (overlays.Count == 0) return;
            if (!overlayView) overlayView = GetComponent<Camera>();
            var run = gmInput.Battle;
            if (!run && gmCity.Inside)
            {
                DrawCityGrid();
                return;
            }
            Vector3 focus = gmWorld.Focus;
            if (!run) DrawTerrain(focus);
            var session = run ? run.Session : gmField.Session;
            var arena = run ? run.Arena : gmField.Arena;
            if (session?.nav == null || arena == null) return;
            if (Overlay("nav.mesh")) DrawSamples(session.nav, arena, focus);
            if (Overlay("nav.links"))
                foreach (var link in session.nav.Map.connectors)
                {
                    var start = arena.World(link.entryUVH);
                    var end = arena.World(link.exitUVH);
                    Stroke(start, end, Gold, 3);
                    Dot(start, PathInk, 7);
                    Dot(end, Color.cyan, 7);
                }
            bool circles = Overlay("troop.agent"), routes = Overlay("troop.path");
            if (!circles && !routes) return;
            foreach (var u in session.units)
            {
                if (u.count <= 0) continue;
                Vector3 center = arena.World(u.position);
                if (circles)
                {
                    Vector3 from = center + Vector3.right * .5f;
                    for (int side = 1; side <= 20; side++)
                    {
                        Vector2 offset = Radial(side * Mathf.PI / 10, .5f);
                        Vector3 to = center + new Vector3(offset.x, 0, offset.y);
                        Stroke(from, to, u.team == 1 ? Color.cyan : PathInk, 2);
                        from = to;
                    }
                }
                if (!routes || u.motor == null || u.motor.Arrived) continue;
                var path = u.motor.CurrentRoute?.waypoints;
                if (path == null) continue;
                for (int i = 1; i < path.Count; i++)
                    Stroke(arena.World(path[i - 1].uvh), arena.World(path[i].uvh), PathInk, 2);
            }
        }
    }
}
#endif
