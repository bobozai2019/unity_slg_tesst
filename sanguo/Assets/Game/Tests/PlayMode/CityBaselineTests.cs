#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using Unity.Profiling;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public abstract class LoadedCityFixture : IsolatedCityFixture
    {
        protected const string Scene = "Assets/Game/Scenes/FourBiomesWorld.unity";
        protected Camera view;
        protected BiomeWorldStreaming world;
        protected WorldTroops troops;
        protected PlayerCity city;
        protected double started, loaded, deployed, ready;
        protected static double Now => Time.realtimeSinceStartupAsDouble;

        [UnitySetUp]
        public IEnumerator Load()
        {
            started = Now;
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(Scene,
                new LoadSceneParameters(LoadSceneMode.Single));
            loaded = Now;
            troops = Object.FindAnyObjectByType<WorldTroops>();
            view = troops.GetComponent<Camera>();
            view.aspect = 9f / 16;
            city = troops.GetComponent<PlayerCity>();
            world = troops.GetComponent<BiomeWorldStreaming>();
            while (troops.Session == null && Now - started < 40) yield return null;
            Assert.NotNull(troops.Session);
            deployed = Now;
            while ((world.InFlight || world.LoadedTiles == 0) && Now - started < 45) yield return null;
            Assert.IsFalse(world.InFlight);
            Assert.Positive(world.LoadedTiles);
            ready = Now;
            Assert.AreEqual(7, troops.Session.units.Length);
            Assert.AreEqual(36, troops.Session.units[0].count);
            Assert.AreEqual(36, troops.Session.units[1].count);
        }

    }

    public sealed partial class CityBaselineTests : LoadedCityFixture
    {
        private Mouse mouse;
        [TearDown]
        public void RestoreMouse()
        {
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
        }

        [UnityTest]
        public IEnumerator IsolatedSceneReady()
        {
            yield return null;
            Assert.IsFalse(city.Inside);
            Assert.IsTrue(troops.Session.nav.IsWalkable(new Vector3(26, 16), "ground"));
        }

        private int Counter(string name)
        {
            return (int)typeof(BiomeWorldStreaming).GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(world);
        }

        [UnityTest, Explicit("One clean editor launch per measurement")]
        public IEnumerator ColdStart()
        {
            var process = System.Diagnostics.Process.GetCurrentProcess();
            double beforeOrder = Now;
            Assert.IsTrue(troops.Session.Order(0, new Vector3(26, 16)));
            double accepted = Now;
            var startPosition = troops.Session.units[0].position;
            while (troops.Session.units[0].position == startPosition && Now - accepted < 5) yield return null;
            Assert.AreNotEqual(startPosition, troops.Session.units[0].position);
            double moved = Now;
            double processSeconds = (System.DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalSeconds;
            Debug.Log(System.FormattableString.Invariant($"ColdStart pid={process.Id} processToTest={processSeconds - (moved - started):F4} load={loaded-started:F4} navigation={deployed-started:F4} firstTileAndCamera={ready-started:F4} order={accepted-started:F4} queryMs={(accepted-beforeOrder)*1000:F3} moved={moved-started:F4} loads={Counter("loads")} failures={Counter("failures")} map={AssetDatabase.GetAssetDependencyHash(Scene)} screen={Screen.width}x{Screen.height}"));
            Assert.Zero(Counter("failures"));
        }

        [UnityTest, Explicit("Focused Game View")]
        public IEnumerator Lens() => Sample("lens");

        [UnityTest, Explicit("Focused Game View")]
        public IEnumerator Tour() => Sample("tour");

        [UnityTest, Explicit("Focused Game View")]
        public IEnumerator Drag() => Sample("drag");

        private void Pointer(Vector3 local, bool held)
        {
            Vector2 p = view.WorldToScreenPoint(troops.WorldPoint(local));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(MouseButton.Left, held));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryCounters
        {
            public uint size, faults;
            public System.UIntPtr peak, resident, pagedPeak, paged, nonPagedPeak, nonPaged, pagefile, pagefilePeak;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetProcessMemoryInfo(System.IntPtr process, ref MemoryCounters counters, uint size);

        private static long Resident(System.IntPtr process)
        {
            var counters = new MemoryCounters { size = (uint)Marshal.SizeOf<MemoryCounters>() };
            if (!GetProcessMemoryInfo(process, ref counters, counters.size))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return (long)counters.resident.ToUInt64();
        }

        private sealed class AllocationScope : System.IDisposable
        {
            private readonly bool wasEnabled = UnityEngine.Profiling.Profiler.enabled;
            public readonly ProfilerRecorder Counter;

            public AllocationScope()
            {
                try
                {
                    UnityEngine.Profiling.Profiler.enabled = true;
                    Counter = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
                }
                catch
                {
                    UnityEngine.Profiling.Profiler.enabled = wasEnabled;
                    throw;
                }
            }

            public void Dispose()
            {
                Counter.Dispose();
                UnityEngine.Profiling.Profiler.enabled = wasEnabled;
            }
        }

        [UnityTest, Explicit("Separate allocation diagnostic")]
        public IEnumerator MemoryDrag() => Sample("drag", true);

        [UnityTest, Explicit("Separate allocation diagnostic")]
        public IEnumerator MemoryLens() => Sample("lens", true);

        [UnityTest, Explicit("Separate allocation diagnostic")]
        public IEnumerator MemoryTour() => Sample("tour", true);

        private struct Frame
        {
            public double time, ms;
            public bool focused, dragging;
            public int tiles, tick, visible;
            public int loads,releases,prepared,pending,gcCollections;
            public long builds,cpuTicks;
            public long queries, allocated, heap, resident, nativeBytes;
            public float size;
        }

        private IEnumerator Sample(string route, bool diagnostic = false)
        {
            bool p1 = route == "manage" || route == "camera";
            bool p4=route=="motion" || route=="attrition";
            string folder = Output((p4 ? "p4-" : route == "pointer" ? "p3-" : p1 ? "p1-" : "p0-") + (diagnostic ? "memory-" : "") + route);
            Assert.IsFalse(Application.isBatchMode);
            var game = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            bool Focused() => Application.isFocused && EditorWindow.focusedWindow == game &&
                UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            float timeout = Time.realtimeSinceStartup + 25;
            while (!Focused() && Time.realtimeSinceStartup < timeout) yield return null;
            Assert.IsTrue(Focused());
            if (route == "drag")
            {
                mouse = InputSystem.AddDevice<Mouse>();
                mouse.MakeCurrent();
            }
            var session = troops.Session;
            File.WriteAllText(Path.Combine(folder, "environment.txt"),
                $"Unity={Application.unityVersion} GPU={SystemInfo.graphicsDeviceName} CPU={SystemInfo.processorType} RAM={SystemInfo.systemMemorySize} " +
                $"screen={Screen.width}x{Screen.height} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} " +
                $"target={Application.targetFrameRate} vsync={QualitySettings.vSyncCount} map={AssetDatabase.GetAssetDependencyHash(Scene)} " +
                $"test={GetType().Module.ModuleVersionId} runtime={typeof(PlayerCity).Module.ModuleVersionId} " +
                $"load={loaded-started} deployed={deployed-started} firstTileAndCamera={ready-started} " +
                $"strengths={string.Join(",", System.Array.ConvertAll(session.units, u => u.count))} seed=deterministic");
            using var allocations = diagnostic ? new AllocationScope() : null;
            if (diagnostic)
            {
                Assert.IsTrue(allocations.Counter.Valid);
                yield return null;
                long before = allocations.Counter.CurrentValue;
                var calibration = new byte[65536];
                long observed = allocations.Counter.CurrentValue - before;
                System.GC.KeepAlive(calibration);
                Debug.Log($"P0 allocation calibration={observed}");
                Assert.GreaterOrEqual(observed, 65536);
                Assert.Positive(Resident(process.Handle));
            }
            var frames = new List<Frame>(24000);
            int step = -1;
            long resident = 0;
            var cycle = p1 ? new Cycle(this, route == "manage") : null;
            using var replay = route == "pointer" ? new PointerReplayDriver(view) : null;
            var combat=p4 ? new FieldCapture(this,route=="attrition") : null;
            double begin = Now, last = begin;
            long nativeBytes = 0;
            while (last - begin < 75 || replay != null && !replay.Finished && last - begin < 76)
            {
                double elapsed = last - begin;
                cycle?.Advance(elapsed);
                replay?.Process(begin);
                combat?.Advance(elapsed);
                int next = (int)(elapsed / 3);
                if (next != step)
                {
                    step = next;
                    if (route == "lens") world.FlyCity(city.Position, step % 2 == 0);
                    if (route == "tour") world.FlyTo(city.Position + new Vector3(150 + 100 * (step % 3), 0, 170), 28);
                    if (route == "drag") Pointer(session.units[0].position, true);
                }
                else if (route == "drag" && elapsed - step * 3 < 2.5)
                {
                    float t = Mathf.PingPong((float)(elapsed - step * 3), 1);
                    Pointer(new Vector3(25.5f + 4 * t, 16.5f), true);
                }
                else if (route == "drag" && troops.Dragging)
                    Pointer(new Vector3(step % 2 == 0 ? 29.5f : 25.5f, 16.5f), false);

                yield return null;
                double now = Now;
                if (frames.Count % 60 == 0)
                {
                    resident = Resident(process.Handle);
                    nativeBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                }
                int visible = 0;
                foreach (var unit in session.units)
                {
                    var point = view.WorldToViewportPoint(troops.WorldPoint(unit.position));
                    if (!city.Inside && point.z > 0 && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1)
                        visible += unit.count;
                }

                frames.Add(new Frame { time = now - begin, ms = (now - last) * 1000, focused = Focused(),
                    dragging = troops.Dragging, tiles = world.LoadedTiles, tick = session.Tick, visible = visible,
                    loads=world.Installed,releases=world.Released,prepared=world.Prepared,pending=world.Requests,
                    gcCollections=System.GC.CollectionCount(0),builds=session.nav.TopologyGraphBuildCount,
                    cpuTicks=session.StepTicks,
                    queries = session.nav.TotalPathQueryCount, size = view.orthographicSize,
                    allocated = diagnostic ? allocations.Counter.LastValue : -1, nativeBytes = nativeBytes, heap = System.GC.GetTotalMemory(false), resident = resident });

                combat?.Record(now-begin,(now-last)*1000);
                last = now;
            }
            using (var file = new StreamWriter(Path.Combine(folder, "frames.csv")))
            {
                file.WriteLine("seconds,ms,focused,dragging,tiles,tick,visibleByAnchor,queries,size,frameGcBytes,heap,residentEvery60,unityAllocatedEvery60,loads,releases,prepared,pending,collections,builds,stepTicks");
                foreach (var row in frames)
                    file.WriteLine(System.FormattableString.Invariant($"{row.time},{row.ms},{row.focused},{row.dragging},{row.tiles},{row.tick},{row.visible},{row.queries},{row.size},{row.allocated},{row.heap},{row.resident},{row.nativeBytes},{row.loads},{row.releases},{row.prepared},{row.pending},{row.gcCollections},{row.builds},{row.cpuTicks}"));
            }
            cycle?.Finish(folder);
            replay?.Finish(folder);
            combat?.Finish(folder);
            Debug.Log($"Capture {route} loads={Counter("loads")} releases={Counter("releases")} failures={Counter("failures")} tiles={world.LoadedTiles}");
            Assert.Zero(Counter("failures"));
            Assert.IsTrue(frames.TrueForAll(f => f.focused), "Focus lost");
            Assert.Greater(session.Tick, frames[0].tick);
            if (route == "drag")
            {
                Assert.IsTrue(frames.Exists(f => f.time > 15 && f.dragging));
                Assert.Greater(session.nav.TotalPathQueryCount, frames[0].queries);
            }
            if (route == "tour") Assert.IsTrue(frames.Exists(f => f.time > 15 && f.visible == 0 && f.tiles > 0));
            if (route == "lens") Assert.IsTrue(frames.Exists(f => f.time > 15 && f.size < PlayerCity.TacticalSize));
        }
    }
}
#endif
