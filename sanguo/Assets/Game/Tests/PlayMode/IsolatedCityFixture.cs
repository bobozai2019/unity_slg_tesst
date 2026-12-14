#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sanguo.Presentation;
using UnityEngine;

namespace Sanguo.Tests
{
    public abstract class IsolatedCityFixture
    {
        private sealed class MemoryStorage : ICityStorage
        {
            public readonly Dictionary<string, string> Values = new();
            public int Reads { get; private set; }

            public bool HasKey(string key)
            {
                Reads++;
                return Values.ContainsKey(key);
            }

            public string GetString(string key) => Values.TryGetValue(key, out var value) ? value : "";
            public bool FailNextWrite;
            public void SetString(string key, string value)
            {
                if (FailNextWrite)
                {
                    FailNextWrite = false;
                    throw new IOException("Injected storage failure");
                }
                Values[key] = value;
            }
            public void Save() { }
        }

        private ICityStorage previousStorage;
        private MemoryStorage memory;
        private int accesses;
        private string destination;
        protected void InterruptNextWrite() => memory.FailNextWrite = true;
        protected virtual bool ExpectStorageReads => true;

        protected string Output(string label)
        {
            if (destination != null) return destination;
            string root = UnityEditor.SessionState.GetString("HexCity.CaptureRoot", "");
            if (string.IsNullOrWhiteSpace(root)) root = Environment.GetEnvironmentVariable("CITY_CAPTURE");
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Application.dataPath, "../../artifacts/tests");
            destination = Path.GetFullPath(Path.Combine(root,
                DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + "-hex-city-" + label));
            Assert.IsFalse(Directory.Exists(destination));
            Directory.CreateDirectory(destination);
            File.WriteAllText(Path.Combine(destination, "test.txt"), TestContext.CurrentContext.Test.FullName);
            Debug.Log("HexCity capture " + destination);
            return destination;
        }

        protected System.Collections.IEnumerator CaptureGameView(string label, string name)
        {
            string path = Path.Combine(Output(label), name + "-game.png");
            ScreenCapture.CaptureScreenshot(path);
            double end = Time.realtimeSinceStartupAsDouble + 8;
            while (!File.Exists(path) && Time.realtimeSinceStartupAsDouble < end) yield return null;
            Assert.IsTrue(File.Exists(path), path);
        }

        [UnityEngine.TestTools.UnitySetUp]
        public System.Collections.IEnumerator Isolate()
        {
            destination = null;
            memory = new MemoryStorage();
            accesses = CityStorage.PreferenceAccesses;
            previousStorage = CityStorage.SwapForTests(memory);
            yield break;
        }

        [TearDown]
        public void Release()
        {
            var active = CityStorage.SwapForTests(previousStorage);
            int delta = CityStorage.PreferenceAccesses - accesses;
            Debug.Log($"HexCity {TestContext.CurrentContext.Test.FullName} storage reads={memory.Reads} prefs={delta}");
            Assert.AreSame(memory, active);
            Assert.Zero(delta);
            if (ExpectStorageReads) Assert.Positive(memory.Reads, "Scene did not query isolated storage");
            else
            {
                Assert.Zero(memory.Reads);
                Assert.IsEmpty(memory.Values);
            }
        }

        [TestFixture]
        public sealed class StorageTests
        {
            [Test]
            public void InterruptedSessionAndRestartLeaveExternalKeysUntouched()
            {
                var external = new MemoryStorage();
                string[] keys = { "v1", "v2.A", "v2.B", "v2.commit.A", "v2.commit.B", "v2.migrated", "v2.staging" };
                const string prefix = "FourBiomesWorld.city.";
                for (int i = 0; i < keys.Length; i += 2)
                    external.SetString(prefix + keys[i], "sentinel-" + i);
                var snapshot = new Dictionary<string, string>(external.Values);
                var original = CityStorage.SwapForTests(external);
                try
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        var prior = CityStorage.SwapForTests(new MemoryStorage());
                        try
                        {
                            foreach (string key in keys)
                            {
                                Assert.IsFalse(CityStorage.Current.HasKey(prefix + key));
                                CityStorage.Current.SetString(prefix + key, "candidate");
                            }
                            if (attempt == 0) throw new IOException("Simulated interruption");
                            CityStorage.Current.Save();
                        }
                        catch (IOException) when (attempt == 0) { }
                        finally { CityStorage.SwapForTests(prior); }
                        Assert.AreSame(external, CityStorage.Current);
                        CollectionAssert.AreEquivalent(snapshot, external.Values);
                        Assert.Zero(external.Reads);
                    }
                }
                finally { CityStorage.SwapForTests(original); }
            }
        }
    }
}
#endif
