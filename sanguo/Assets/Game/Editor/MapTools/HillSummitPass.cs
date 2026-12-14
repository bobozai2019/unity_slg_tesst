using System;
using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Editor
{
    internal static partial class HillRoadBuilder
    {
        // A crest may open onto a small ledge below a second cliff. Work on the
        // actual four-corner clearance after grading, including the unchanged water mask.
        private sealed class SummitPass
        {
            private static readonly int[] Directions = { -W,-1,1,W,-W-1,-W+1,W-1,W+1 };
            private const int LowlandSize = 512;
            private const int MinSummitLevel = 46;
            private const int ValleyLevel = 38;
            private readonly byte[] source, heights, mask, trial, marks;
            private readonly int[] original;
            private readonly bool[] keepOpen;
            private readonly List<Shelf> originalTops;
            private readonly List<HillRoad> roads;
            private List<Shelf> shelves;
            private int[] label, level;

            internal SummitPass(byte[] samples, List<HillRoad> passes)
            {
                source = samples;
                roads = passes;
                heights = (byte[])samples.Clone();
                mask = new byte[samples.Length];
                marks = new byte[samples.Length];
                keepOpen = new bool[samples.Length];
                foreach (var road in roads)
                {
                    road.Grade(source,heights,mask);
                    Protect(road);
                }
                trial = (byte[])heights.Clone();
                originalTops = Measure(source,out _,out original);
                originalTops.RemoveAll(p => IsBasin(p) || p.cells.Count < 8 ||
                    !p.cells.Exists(i => original[i] >= MinSummitLevel));
            }

            private static bool IsBasin(Shelf shelf) =>
                shelf.low <= ValleyLevel && shelf.cells.Count >= LowlandSize;

            private bool Basin(int i) => label[i] > 0 && IsBasin(shelves[label[i]-1]);

            private static IEnumerable<int> Corridor(HillRoad road)
            {
                int dx = Math.Sign(road.end%W-road.start%W);
                int row = W*Math.Sign(road.end/W-road.start/W);
                for (int i=road.start; i!=road.end; i+=dx+row)
                {
                    yield return i;
                    // A disc moving diagonally overlaps both cells beside the shared corner.
                    if (dx==0 || row==0) continue;
                    yield return i+dx;
                    yield return i+row;
                }
                yield return road.end;
            }

            private void Protect(HillRoad road)
            {
                foreach (int i in Corridor(road)) keepOpen[i] = true;
            }

            private int Peak(Shelf shelf)
            {
                int peak = shelf.cells[0];
                foreach (int i in shelf.cells)
                    if (level[i] > level[peak]) peak = i;
                return peak;
            }

            private bool HasLanding(Shelf shelf)
            {
                int count = 0;
                foreach (int i in shelf.cells)
                    if (Basin(i) && ++count >= 4) return true;
                return false;
            }

            private List<Shelf> Disconnected()
            {
                shelves = Measure(heights,out label,out level);
                // Include small but broad ledges. Single rock tips and narrow cliff
                // fragments are obstacles, unless they were part of an original top.
                var goals = shelves.FindAll(p => !IsBasin(p) && p.cells.Count>=4 &&
                    p.cells.Exists(i => level[i]>=MinSummitLevel) &&
                    (p.cells.Count>=8 || p.cells.Exists(i => label[i]==label[i+1] &&
                        label[i]==label[i+W] && label[i]==label[i+W+1])));
                foreach (var top in originalTops)
                {
                    if (HasLanding(top)) continue;
                    Shelf largest = null;
                    foreach (int i in top.cells)
                    {
                        if (label[i]<=0 || Basin(i)) continue;
                        var fragment = shelves[label[i]-1];
                        if (largest==null || largest.cells.Count<fragment.cells.Count) largest = fragment;
                    }
                    if (largest!=null && largest.cells.Count>=2 && !goals.Contains(largest)) goals.Add(largest);
                }
                goals.Sort((a,b) => a.cells.Count!=b.cells.Count
                    ? b.cells.Count.CompareTo(a.cells.Count) : a.cells[0].CompareTo(b.cells[0]));
                foreach (var goal in goals) keepOpen[Peak(goal)] = true;
                return goals;
            }

            internal void Connect()
            {
                int before = roads.Count;
                // Recheck after every batch since a new shoulder can divide an adjacent shelf.
                for (int pass=0; pass<=6; pass++)
                {
                    var goals = Disconnected();
                    if (goals.Count==0)
                    {
                        for (int i=0; i<keepOpen.Length; i++)
                            if (keepOpen[i] && !Basin(i)) throw new InvalidOperationException($"Isolated hill route at {i}");
                        foreach (var top in originalTops)
                            if (!HasLanding(top)) throw new InvalidOperationException($"Missing hill landing at {top.cells[0]}");
                        Debug.Log($"Connected {originalTops.Count} hilltops with {roads.Count-before} supplementary grades");
                        return;
                    }
                    int count = roads.Count;
                    if (pass<6)
                        foreach (var goal in goals) ConnectShelf(goal);
                    if (roads.Count==count)
                        throw new InvalidOperationException($"No safe grade to {goals.Count} hilltops, first sample {Peak(goals[0])}");
                }
            }

            private void ConnectShelf(Shelf shelf)
            {
                int peak = Peak(shelf);
                var choices = new List<(int cost,int start,int end)>();
                foreach (int end in shelf.cells)
                {
                    if (!Interior(end) || original[end]<level[peak]-10) continue;
                    foreach (int step in Directions)
                    for (int n=1; n<=16; n++)
                    {
                        int start = end+step*n;
                        if (!Interior(start) || level[start]==0) break;
                        int rise = original[end]-original[start];
                        if (n<3 || !Basin(start) || Math.Abs(rise)<16 || Math.Abs(rise)>8*n) continue;
                        int cut = 0;
                        for (int j=0; j<=n; j++)
                            cut = Math.Max(cut,Math.Abs(level[end+step*j]-original[end]+rise*j/n));
                        // Prefer an approach from below, with a clear cell behind its foot.
                        // A connected higher shelf can also provide a descending saddle.
                        int cost = (rise<0 ? 200 : 0) + (Basin(start+step) ? 0 : 120);
                        choices.Add((cost+3*cut+2*n+level[peak]-original[end],start,end));
                    }
                }
                choices.Sort();
                foreach (var choice in choices)
                {
                    bool reverse = original[choice.start] > original[choice.end];
                    var road = new HillRoad
                    {
                        start = reverse ? choice.end : choice.start,
                        end = reverse ? choice.start : choice.end
                    };
                    if (!TryCut(road,choice.end,peak,shelf)) continue;
                    Protect(road);
                    roads.Add(road);
                    return;
                }
            }

            private bool Open(int i)
            {
                int a=trial[i], b=trial[i+1], c=trial[i+W], d=trial[i+W+1];
                int min = Math.Min(Math.Min(a,b),Math.Min(c,d));
                return min>0 && Math.Max(Math.Max(a,b),Math.Max(c,d))-min<=FourBiomesGrid.MaxStep;
            }

            private bool LandingConnected(int end, int peak, Shelf shelf)
            {
                var visited = new HashSet<int> { end };
                var queue = new List<int> { end };
                void Visit(int j)
                {
                    if (label[j]==label[peak] && Open(j) && visited.Add(j)) queue.Add(j);
                }
                for (int k=0; k<queue.Count; ++k)
                {
                    int i=queue[k];
                    Visit(i-1); Visit(i+1); Visit(i-W); Visit(i+W);
                }
                return visited.Contains(peak) && visited.Count>=Math.Min(4,shelf.cells.Count);
            }

            private bool TryCut(HillRoad road, int end, int peak, Shelf shelf)
            {
                int x0 = Math.Min(road.start%W,road.end%W)-1;
                int x1 = Math.Max(road.start%W,road.end%W)+2;
                int y0 = Math.Min(road.start/W,road.end/W)-1;
                int y1 = Math.Max(road.start/W,road.end/W)+2;
                bool valid = road.TryGrade(source,trial,marks);
                // One changed vertex affects four cells. Preserve earlier approaches
                // and reject cuts that shift the centre of an existing road by >0.4m.
                for (int y=y0-1; y<=y1 && valid; ++y)
                for (int x=x0-1; x<=x1; ++x)
                {
                    int i = y*W+x;
                    if ((keepOpen[i] && !Open(i)) ||
                        (marks[i]!=0 && mask[i]>=128 && Math.Abs(trial[i]-heights[i])>4))
                    {
                        valid = false;
                        break;
                    }
                }
                if (valid)
                    foreach (int i in Corridor(road))
                        if (!Open(i)) { valid=false; break; }
                valid = valid && LandingConnected(end,peak,shelf);
                // Trial and committed buffers agree outside the small grading footprint.
                for (int y=y0; y<=y1; y++)
                {
                    int i = y*W+x0;
                    Array.Clear(marks,i,x1-x0+1);
                    if (!valid) Array.Copy(heights,i,trial,i,x1-x0+1);
                }
                if (valid) road.Grade(source,heights,mask);
                return valid;
            }
        }
    }
}
