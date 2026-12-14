using System;
using System.Collections.Generic;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Presentation
{
    // Upload launch snapshots only. The GPU animates short streaks and one dust patch per squad.
    internal sealed class LocalVolleyEffects : IDisposable
    {
        private const int VertexLimit = 60000;
        private static readonly int Clock = Shader.PropertyToID("_VolleyClock");
        private readonly Material material;
        private readonly List<Mesh> batches = new();
        private readonly List<Vector3> starts = new();
        private readonly List<Vector4> targets = new();
        private readonly List<Vector4> ribbons = new();
        private readonly List<int> indices = new();
        private LocalBattleSession source;
        private int lastVolley, segments, batchCount;
        private float expires;
        private Bounds bounds;

        public LocalVolleyEffects(Shader shader)
        {
            material = new Material(shader);
        }

        public void Draw(LocalBattleSession battle, LocalBattleArena arena, Camera view, float tick)
        {
            if (battle.Volleys == 0) return;
            float size = view.orthographicSize;
            int detail = size < 18 ? 5 : size < 38 ? 3 : size < 92 ? 2 : 1;
            if (source != battle || lastVolley != battle.Volleys || detail != segments)
            {
                source = battle;
                lastVolley = battle.Volleys;
                segments = detail;
                Rebuild(battle, arena, tick);
            }
            if (tick >= expires) return;
            float pixel = 2 * view.orthographicSize / Mathf.Max(1, view.pixelHeight);
            material.SetVector(Clock, new Vector4(tick, battle.FlightTicks, battle.ArcHeight, pixel));
            for (int i = 0; i < batchCount; i++)
                Graphics.DrawMesh(batches[i], Matrix4x4.identity, material, 0, view, 0, null, false, false, false);
        }

        private void Rebuild(LocalBattleSession battle, LocalBattleArena arena, float tick)
        {
            batchCount = 0;
            expires = 0;
            int stride = 2 * (segments + 1);
            int cap = segments == 1 ? 1 : battle.ArrowsPerVolley;
            // Even at the closest zoom, (12 x 12 + 4) x 400 = 59,200 vertices.
            int vertices = Mathf.Min(VertexLimit, battle.ArcherSquads * (cap * stride + 4));
            int elements = battle.ArcherSquads * (cap * segments + 1) * 6;
            if (starts.Capacity < vertices)
                starts.Capacity = targets.Capacity = ribbons.Capacity = vertices;
            if (indices.Capacity < elements) indices.Capacity = elements;
            var layout = battle.RenderLayout;
            float timing = Mathf.Min(1, battle.FlightTicks / 7f);
            int id = 0;
            foreach (var unit in battle.units)
            {
                id++;
                int count = Mathf.Min(cap, unit.launchArrows);
                int endTick = unit.launchTick + battle.FlightTicks + 4;
                if (!unit.archer || count <= 0 || tick >= endTick) continue;
                expires = Mathf.Max(expires, endTick);
                Vector3 from = arena.World(unit.launchFrom) + Vector3.up * .74f;
                Vector3 to = arena.World(unit.launchTo) + Vector3.up * .4f;
                Vector3 path = to - from;
                Vector3 side = Vector3.Cross(Vector3.up, path).normalized;
                Vector3 along = Vector3.Cross(side, Vector3.up);
                float spread = Mathf.Min(path.magnitude * .24f,
                    Mathf.Max(.32f, (layout.Columns - 1) * layout.Spacing * .5f) * battle.ArrowSpread);
                float offset = ((id * 37 + unit.launchTick * 13) & 63) * (1.2f / 63);
                int first = (count * 5 + 11) / 12;
                int second = (count * 9 + 11) / 12;
                int primary = Mathf.Min(count, count > 8 ? 3 : 2);
                int step = count == 5 || count == 10 ? 3 : 5;
                if (starts.Count + stride * count + 4 > VertexLimit) Flush();
                for (int i = 0; i < count; i++)
                {
                    // Interleave the three releases across the line instead of sweeping end to end.
                    int seed = (i * 17 + id * 7 + unit.launchTick) & 31;
                    float lane = count == 1 ? 0 : 2f * ((i * step) % count) / (count - 1) - 1;
                    float depth = count == 1 ? 0 : (seed / 31f - .5f) * spread;
                    float hand = count == 1 ? .065f * battle.ArrowSpread : 0;
                    Vector3 start = from + side * (spread * lane + hand) + along * (depth * .65f);
                    Vector3 end = to + side * (spread * lane * .76f + hand) - along * (depth * .5f);
                    int wave = i < first ? 0 : i < second ? 1 : 2;
                    float delay = timing * (offset + wave);
                    bool main = i * primary / count != (i + 1) * primary / count;
                    float strength = segments > 2 || main ? 1 : .19f;
                    float lift = (unit.team == 0 ? 1 : -1) * (.88f + seed * .008f);
                    Arrow(start, end, unit.launchTick, delay, lift, strength);
                }
                Vector4 impact = new Vector4(to.x, to.y, to.z, unit.launchTick);
                float arrival = timing * (offset - .6f) * .65f;
                Pair(to, impact, 2, arrival, 1, false);
                Pair(to, impact, 4, arrival, 1, true);
            }
            Flush();
        }

        private void Arrow(Vector3 start, Vector3 end, int launchTick, float delay, float lift, float strength)
        {
            if (starts.Count == 0) bounds = new Bounds(start, Vector3.zero);
            bounds.Encapsulate(start);
            bounds.Encapsulate(end);
            Vector4 target = new Vector4(end.x, end.y, end.z, launchTick);
            for (int i = 0; i <= segments; i++)
                Pair(start, target, (float)i / segments, delay, lift, i != 0, strength);
        }

        private void Pair(Vector3 start, Vector4 target, float u, float delay, float lift, bool connect, float strength = 1)
        {
            int n = starts.Count;
            starts.Add(start);
            starts.Add(start);
            targets.Add(target);
            targets.Add(target);
            ribbons.Add(new Vector4(-strength, u, delay, lift));
            ribbons.Add(new Vector4(strength, u, delay, lift));
            if (!connect) return;
            indices.Add(n - 2); indices.Add(n - 1); indices.Add(n);
            indices.Add(n); indices.Add(n - 1); indices.Add(n + 1);
        }

        private void Flush()
        {
            if (starts.Count == 0) return;
            if (batchCount == batches.Count)
            {
                var next = new Mesh { name = "Squad volley ribbons" };
                next.MarkDynamic();
                batches.Add(next);
            }
            Mesh mesh = batches[batchCount++];
            mesh.Clear();
            mesh.SetVertices(starts);
            mesh.SetUVs(0, targets);
            mesh.SetUVs(1, ribbons);
            mesh.SetTriangles(indices, 0, false);
            // Include the projected flight envelope and the dust patch.
            bounds.Expand(32);
            mesh.bounds = bounds;
            starts.Clear();
            targets.Clear();
            ribbons.Clear();
            indices.Clear();
        }

        public void Dispose()
        {
            foreach (var batch in batches) UnityEngine.Object.Destroy(batch);
            UnityEngine.Object.Destroy(material);
        }
    }
}
