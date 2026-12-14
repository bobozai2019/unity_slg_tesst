using System;
using System.IO;
using UnityEngine;

namespace Sanguo.Platform
{
    [Serializable]
    public sealed class LocalBattleSample
    {
        public Sanguo.Data.LocalBattleConfig settings;
        public string device, graphics, unity, build, mapHash, artHash;
        public Vector3 city, center;
        public int width, height, frames, over50, over100;
        public float size, fps, p95, p99, maxMs;
        public bool focused = true;
        public long heapStart, heapEnd;
        public int collections;
        public string mode, outcome, renderer, route;
        public int archerSquads, volleys, lastVolleyArrows;
        public int alive, visible, drawn, minDrawn = int.MaxValue, maxDrawn, flags, corpses, batches, tiles, attacking, ticks;
        public int squads, peakTiles;
        public bool holdStrength, lod;
        public uint stateHash;
        public double setupMs, firstDrawMs;
        public int maxAttacking, minTiles = int.MaxValue;
        public long allocatedBytes = -1;
        public int[] drawHistogram = new int[1 + (14800 + 35) / 36];
#if UNITY_EDITOR
        private long allocatedStart;
#endif
        public float maxLag, peakHeapMiB;
        public int moving, minMoving = int.MaxValue;
        public string[] longFrames;
        public long queries, builds;
        public double pathMs, bakeMs, simulationMs, presentationMs;

        private readonly float[] times = new float[65536];
        private double last, start;
        private int initialCollections;
        private readonly System.Collections.Generic.List<string> spikes = new();

        public void Begin(Camera camera, Vector3 focus, Vector3 site, string sceneHash, string atlasHash)
        {
            unity = Application.unityVersion;
            build = Application.platform + "/" + Application.buildGUID;
            device = SystemInfo.deviceModel + "/" + SystemInfo.processorType;
            graphics = SystemInfo.graphicsDeviceName + "/" + SystemInfo.graphicsDeviceType;
            width = camera.pixelWidth;
            height = camera.pixelHeight;
            center = focus;
            size = camera.orthographicSize;
            city = site;
            mapHash = sceneHash;
            artHash = atlasHash;
            heapStart = GC.GetTotalMemory(false);
            initialCollections = GC.CollectionCount(0);
#if UNITY_EDITOR
            allocatedStart = GC.GetAllocatedBytesForCurrentThread();
#endif
            start = last = Time.realtimeSinceStartupAsDouble;
        }

        public bool Record(float seconds)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float ms = (float)((now - last) * 1000);
            last = now;
            focused &= Application.isFocused;
            times[frames++] = ms;
            drawHistogram[Mathf.Clamp((drawn + 35) / 36, 0, drawHistogram.Length - 1)]++;
            if (ms > 50)
            {
                over50++;
                spikes.Add($"{frames}/{ms:F2}/{drawn}/{tiles}");
            }
            if (frames % 30 == 1) peakHeapMiB = Mathf.Max(peakHeapMiB, GC.GetTotalMemory(false) / 1048576f);
            if (ms > 100) over100++;
            if (now - start < seconds && frames < times.Length) return false;
            heapEnd = GC.GetTotalMemory(false);
#if UNITY_EDITOR
            allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedStart;
#endif
            collections = GC.CollectionCount(0) - initialCollections;
            fps = (float)(frames / (now - start));
            Array.Sort(times, 0, frames);
            p95 = times[Mathf.CeilToInt(frames * .95f) - 1];
            p99 = times[Mathf.CeilToInt(frames * .99f) - 1];
            maxMs = times[frames - 1];
            longFrames = spikes.ToArray();
            return true;
        }

        public void Export()
        {
            string json = JsonUtility.ToJson(this);
#if UNITY_EDITOR
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../artifacts/tests",
                DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-four-biomes-battle"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "sample.json"), json);
#endif
            Debug.Log("[LocalBattle] " + json);
        }
    }
}
