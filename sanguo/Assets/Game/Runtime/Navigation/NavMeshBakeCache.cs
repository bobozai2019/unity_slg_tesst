using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sanguo.Data;

namespace Sanguo.Navigation
{
    [Serializable]
    public sealed class NavMeshBakeReport
    {
        public string sourceHash, profileId;
        public int builtWorlds, reusedWorlds, surfaceCount;
        public double bakeMilliseconds;
        public List<string> rebuiltRegionIds = new();
    }

    // Cache generated Unity navigation data, never a custom search graph.
    public sealed class NavMeshBakeCache : IDisposable
    {
        private sealed class Entry
        {
            public UnityNavMeshWorld world;
            public long touched;
        }
        private readonly Dictionary<(string map, string source, int compiler, int revision, float radius, string medium, string traffic), Entry> entries = new();
        private long serial;
        private PrebakedNavigationCatalog prebaked;
        public void BindPrebaked(MapDefinition map, PrebakedNavigationCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            catalog.Validate(map, catalog.agentRadius, catalog.movementMedium);
            Dispose();
            prebaked = catalog;
            meshCount=catalog.data.Count;
            regionCount=catalog.regions.Count;
            seamCount=catalog.regionLinks.Count;
        }
        private int meshCount,regionCount,seamCount;
        internal bool Available(MapDefinition map)
        {
            if(map.worldGrid==null) return true;
            if(!prebaked || prebaked.sourceHash!=map.sourceHash || prebaked.worldRevision!=map.worldRevision ||
                prebaked.data.Count!=meshCount || prebaked.regions.Count!=regionCount ||
                prebaked.regionLinks.Count!=seamCount) return false;
            return !prebaked.data.Exists(x=>!x);
        }
        public int Evictions { get; private set; }
        public int Hits { get; private set; }
        public long CachedNativeBytes => entries.Values.Where(x => !x.world.IsDisposed)
            .SelectMany(x => x.world.BakeData).Distinct()
            .Sum(data => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(data));
        public int ActiveWorldCount => entries.Values.Count(e => !e.world.IsDisposed);
        public NavMeshBakeReport LastReport { get; private set; } = new();

        public UnityNavMeshWorld Get(MapDefinition map, NavigationAgentProfile profile, SquadRoutingObstacles traffic = null, Action<string, double> observer = null)
        {
            string signature = traffic == null ? "" : string.Join(";", traffic.Bodies.Select(b =>
                b.position.x.ToString("R", CultureInfo.InvariantCulture) + "," + b.position.y.ToString("R", CultureInfo.InvariantCulture) + "," +
                b.position.z.ToString("R", CultureInfo.InvariantCulture) + "," + b.radius.ToString("R", CultureInfo.InvariantCulture)).OrderBy(s => s, StringComparer.Ordinal));
            var key = (map.mapId, map.sourceHash, map.compilerVersion, map.worldRevision, profile.radius, profile.movementMedium, signature);
            LastReport = new NavMeshBakeReport { sourceHash = map.sourceHash, profileId = profile.profileId, surfaceCount = map.surfaces.Count };
            if (entries.TryGetValue(key, out var entry) && !entry.world.IsDisposed)
            {
                Hits++;
                entry.touched = ++serial;
                LastReport.reusedWorlds = 1;
                return entry.world;
            }
            foreach (var stale in entries.Where(p => p.Value.world.IsDisposed).Select(p => p.Key).ToArray()) entries.Remove(stale);
            while (entries.Count >= 8)
            {
                var oldest = entries.OrderBy(p => p.Value.touched).First();
                Evictions++;
                oldest.Value.world.Dispose(); entries.Remove(oldest.Key);
            }
            UnityNavMeshWorld world;
            if (prebaked != null)
            {
                prebaked.Validate(map, profile.radius, profile.movementMedium);
                world = new UnityNavMeshWorld(map, prebaked, profile.radius, traffic, observer);
            }
            else
            {
                UnityNavMeshWorld shared = null;
                if (map.singleLayer && traffic != null &&
                    entries.TryGetValue((map.mapId, map.sourceHash, map.compilerVersion, map.worldRevision,
                        profile.radius, profile.movementMedium, ""), out var baseline) && !baseline.world.IsDisposed)
                    shared = baseline.world;
                world = new UnityNavMeshWorld(map, profile.radius, traffic, 128, shared);
            }
            entries[key] = new Entry { world = world, touched = ++serial };
            LastReport.builtWorlds = prebaked != null ? 0 : 1;
            LastReport.reusedWorlds = LastReport.builtWorlds == 0 ? 1 : 0;
            LastReport.rebuiltRegionIds.AddRange(world.RebuiltRegionIds);
            LastReport.bakeMilliseconds = world.BuildMilliseconds;
            return world;
        }

        public void Clear() => Dispose();
        public void Dispose()
        {
            foreach (var entry in entries.Values) entry.world.Dispose();
            entries.Clear();
            prebaked = null;
        }
    }
}
