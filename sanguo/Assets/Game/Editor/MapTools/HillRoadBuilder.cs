using System;
using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Editor
{
    // The existing map has 2m samples. Label disconnected shelves at bake time only.
    // Movement and detours still use Unity NavMesh on the resulting graded terrain.
    internal static partial class HillRoadBuilder
    {
        private const int W = 528, H = 960;

        private sealed class Shelf
        {
            public int low = 255;
            public readonly List<int> cells = new();
        }

        public static List<HillRoad> Find(byte[] samples, SystemCityGeometry city, TerraceGeometry ridge)
        {
            // Check the completed terrain, since grading one entrance can seal a neighbouring valley.
            var failedFeet = new HashSet<int>();
            for (int attempt = 0; attempt < 12; ++attempt)
            {
                var roads = Select(samples,failedFeet,out var labels,out var shelves);
                while (true)
                {
                    var grid = new FourBiomesGrid(samples,city,ridge,roads);
                    var bad = IsolatedEntrances(grid,labels,shelves);
                    if (bad.Count == 0)
                    {
                        new SummitPass(samples,roads).Connect();
                        return roads;
                    }
                    failedFeet.UnionWith(bad);
                    if (attempt < 11) break;
                    roads.RemoveAll(r => bad.Contains(r.start));
                }
            }
            throw new InvalidOperationException("No stable hill grade");
        }

        private static HashSet<int> IsolatedEntrances(FourBiomesGrid grid,int[] labels,List<Shelf> shelves)
        {
            var connected = new int[labels.Length];
            var queue = new int[labels.Length];
            var counts = new Dictionary<(int,int),int>();
            int group = 0, tail = 0;
            void Visit(int i)
            {
                if ((uint)i >= connected.Length || i%W == W-1 || connected[i] != 0 ||
                    !grid.Land(FourBiomesGrid.Left+2+2*(i%W)-FourBiomesGrid.OffsetX,
                               FourBiomesGrid.Bottom+2+2*(i/W)-FourBiomesGrid.OffsetZ)) return;
                connected[i] = group;
                queue[tail++] = i;
                var key = (group,labels[i]);
                counts.TryGetValue(key,out int n);
                counts[key] = n+1;
            }
            foreach (var road in grid.Roads)
            {
                if (connected[road.start] != 0) continue;
                group++;
                tail = 0;
                Visit(road.start);
                for (int head = 0;head < tail;++head)
                {
                    int i = queue[head];
                    Visit(i-1); Visit(i+1); Visit(i-W); Visit(i+W);
                }
            }
            var bad = new HashSet<int>();
            foreach (var road in grid.Roads)
            {
                int basin = labels[road.start], plateau = labels[road.end];
                int id = connected[road.start];
                if (id == 0 || id != connected[road.end] ||
                    counts[(id,basin)] < Math.Min(128,Math.Max(8,shelves[basin-1].cells.Count/2)) ||
                    counts[(id,plateau)] < 4) bad.Add(road.start);
            }
            return bad;
        }

        private static List<Shelf> Measure(byte[] samples, out int[] label, out int[] height)
        {
            int n = W * H;
            var heights = new int[n];
            var labels = new int[n];
            var shelves = new List<Shelf>();
            label = labels;
            height = heights;
            for (int i = 0; i < n - W; ++i)
            {
                if (i % W == W-1) continue;
                int a = samples[i], b = samples[i+1], c = samples[i+W], d = samples[i+W+1];
                int low = Math.Min(Math.Min(a,b), Math.Min(c,d));
                int high = Math.Max(Math.Max(a,b), Math.Max(c,d));
                if (low == 0) continue;
                heights[i] = (a+b+c+d+2)/4;
                if (high-low <= FourBiomesGrid.MaxStep) labels[i] = -1;
            }
            for (int i = 0; i < n; i++)
            {
                if (labels[i] != -1) continue;
                var shelf = new Shelf();
                shelves.Add(shelf);
                void Take(int j)
                {
                    if ((uint)j >= n || labels[j] != -1) return;
                    labels[j] = shelves.Count;
                    shelf.cells.Add(j);
                    shelf.low = Math.Min(shelf.low,heights[j]);
                }
                Take(i);
                for (int k = 0; k < shelf.cells.Count; ++k)
                {
                    int p = shelf.cells[k];
                    Take(p-1); Take(p+1); Take(p-W); Take(p+W);
                }
            }
            return shelves;
        }

        private static List<HillRoad> Select(byte[] samples,HashSet<int> failedFeet,
            out int[] labels,out List<Shelf> components)
        {
            var shelves = Measure(samples, out var label, out var height);
            labels = label;
            components = shelves;
            var claimed = new bool[samples.Length];
            var roads = new List<HillRoad>();
            var dirs = new[] { -W, -1, 1, W, -W-1, -W+1, W-1, W+1 };
            var candidates = shelves.FindAll(s => s.low >= 46 && s.cells.Count >= 8);
            candidates.Sort((a,b) => a.cells.Count != b.cells.Count
                ? b.cells.Count.CompareTo(a.cells.Count) : a.cells[0].CompareTo(b.cells[0]));
            foreach (var shelf in candidates)
            {
                int best = int.MaxValue, crest = -1, foot = -1;
                foreach (int from in shelf.cells)
                {
                    if (!Interior(from) || claimed[from]) continue;
                    foreach (int step in dirs)
                    {
                        if (label[from+step] != label[from]) continue;
                        for (int length = 1; length <= 16; ++length)
                        {
                            int to = from + step * length;
                            if (!Interior(to) || height[to] == 0 || claimed[to]) break;
                            int rise = height[from]-height[to];
                            if (length < 3 || rise < 16 || rise > 8*length ||
                                label[to] <= 0 || shelves[label[to]-1].low > 38 ||
                                label[to-step] != label[to] || failedFeet.Contains(to)) continue;
                            // Prefer shallow natural saddles and short south-facing cuts.
                            int cut = 0;
                            bool dry = true;
                            for (int j = 0; j <= length && dry; ++j)
                            {
                                int p = from + step*j;
                                cut = Math.Max(cut, Math.Abs(height[p]-height[from]+rise*j/length));
                                for (int y=-2; y<=2 && dry; ++y)
                                for (int x=-2; x<=2; ++x)
                                    if (height[p+y*W+x] == 0) { dry=false; break; }
                            }
                            int score = 3*cut + 2*length + (step > 1 ? 10 : 0);
                            if (dry && score < best)
                            {
                                best=score;
                                crest=from;
                                foot=to;
                            }
                            if (dry) break;
                        }
                    }
                }
                if (foot < 0) continue;
                var road = new HillRoad { start = foot, end = crest };
                roads.Add(road);
                int stride = Math.Sign(crest%W-foot%W) + W*Math.Sign(crest/W-foot/W);
                for (int cell=foot; ;cell+=stride)
                {
                    for (int y=-3; y<=3; ++y)
                    for (int x=-3; x<=3; ++x)
                        claimed[cell+y*W+x]=true;
                    if (cell==crest) break;
                }
            }
            Debug.Log($"Hill roads: {roads.Count} passes on {candidates.Count} elevated shelves");
            return roads;
        }

        private static bool Interior(int i) =>
            i%W >= 3 && i%W < W-4 && i/W >= 3 && i/W < H-4;
    }
}
