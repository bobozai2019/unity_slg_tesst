using System;
using System.IO;
using System.Collections;
using System.Threading;
using NUnit.Framework;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class LocalAssetBundleSourceTests
    {
        private string directory, file;
        private static BundleResourceDefinition Definition(string key = "shared", string path = "visual.bundle", string hash = null) => new()
        {
            key = key,
            relativeFile = path,
            assetName = "assets/visual.asset",
            sha256 = hash ?? new string ('a', 64)
        };
        [SetUp]
        public void Setup()
        {
            directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.tmp/biome-bundle-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(directory);
            file = Path.Combine(directory, "visual.bundle");
        }

        [TearDown]
        public void Cleanup()
        {
            // Delete only this exact scratch file and the empty task directory.
            if (File.Exists(file))
                File.Delete(file);
            Directory.Delete(directory);
        }

        [TestCase("../outside.bundle")]
        [TestCase("nested/../../outside.bundle")]
        public void BundleCannotEscapeContentDirectory(string path)
        {
            Assert.Throws<ArgumentException>(() => new LocalAssetBundleSource(directory, new[] { Definition(path: path) }));
        }

        [Test]
        public void AbsoluteBundlePathIsRejected()
        {
            Assert.Throws<ArgumentException>(() => new LocalAssetBundleSource(directory, new[] { Definition(path: file) }));
        }

        [TestCase("")]
        [TestCase("not-a-hash")]
        public void InvalidHashIsRejectedBeforeAnyNativeLoad(string hash)
        {
            Assert.Throws<ArgumentException>(() => new LocalAssetBundleSource(directory, new[] { Definition(hash: hash) }));
        }

        [Test]
        public void SameBundleCannotBeLoadedUnderTwoResourceKeys()
        {
            Assert.Throws<ArgumentException>(() => new LocalAssetBundleSource(directory, new[] { Definition(), Definition("other") }));
            Assert.Throws<ArgumentException>(() => new LocalAssetBundleSource(directory, new[] { Definition(), Definition("other", "copy.bundle") }));
        }

        [Test]
        public void MissingFileAndUnknownKeyFailWithoutLeakingNativeOperations()
        {
            using var source = new LocalAssetBundleSource(directory, new[] { Definition() });
            int calls = 0;
            source.Load("missing", (value, error) =>
            {
                Assert.That(value, Is.Null);
                Assert.That(error, Does.StartWith("LOAD_FAILED"));
                calls++;
            });
            source.Load("shared", (value, error) =>
            {
                Assert.That(value, Is.Null);
                Assert.That(error, Does.StartWith("LOAD_FAILED"));
                calls++;
            });
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(source.IsQuiescent, Is.True);
        }

        [Test]
        public void CorruptFileHashFailsBeforeUnityParsesTheBundle()
        {
            File.WriteAllText(file, "not an AssetBundle");
            using var source = new LocalAssetBundleSource(directory, new[] { Definition() });
            int calls = 0;
            source.Load("shared", (value, error) =>
            {
                calls++;
                Assert.That(value, Is.Null);
                Assert.That(error, Does.Contain("hash mismatch"));
            });
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(source.ActiveLoads, Is.Zero);
            Assert.That(source.LoadedBundles, Is.Zero);
        }

        [Test]
        public void SourceSnapshotsDefinitionsAndClosedSourceRejectsNewLoads()
        {
            File.WriteAllText(file, "not an AssetBundle");
            var definition = Definition();
            using var source = new LocalAssetBundleSource(directory, new[] { definition });
            definition.key = "changed";
            definition.relativeFile = "../outside";
            string result = null;
            source.Load("shared", (value, error) => result = error);
            Assert.That(result, Does.Contain("hash mismatch"));
            source.Dispose();
            source.Load("shared", (value, error) => result = error);
            Assert.That(result, Is.EqualTo("SOURCE_CLOSED"));
            Assert.That(source.IsQuiescent, Is.True);
        }

        [UnityTest]
        public IEnumerator LargeHashFailureIsAsynchronousAndCompletesOnUnityThread()
        {
            File.WriteAllBytes(file, new byte[2 * 1024 * 1024]);
            using var source = new LocalAssetBundleSource(directory, new[] { Definition() });
            int calls = 0, callbackThread = 0, mainThread = Thread.CurrentThread.ManagedThreadId;
            string failure = null;
            source.Load("shared", (value, error) => { calls++; callbackThread = Thread.CurrentThread.ManagedThreadId; failure = error; });
            Assert.That(calls, Is.Zero, "A large hash must not run inside Load");
            Assert.That(source.ActiveVerifications, Is.EqualTo(1));
            Assert.That(source.ActiveNativeLoads, Is.Zero);
            double deadline = UnityEditor.EditorApplication.timeSinceStartup + 30;
            while (!source.IsQuiescent && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(source.IsQuiescent, Is.True);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(callbackThread, Is.EqualTo(mainThread));
            Assert.That(failure, Does.Contain("hash mismatch"));
            Assert.That(source.LoadedBundles, Is.Zero, "Corrupt bytes must never reach Unity's parser");
        }

        [UnityTest]
        public IEnumerator CloseDuringLargeHashDrainsWithoutStartingANativeBundle()
        {
            File.WriteAllBytes(file, new byte[16 * 1024 * 1024]);
            using var source = new LocalAssetBundleSource(directory, new[] { Definition() });
            int calls = 0;
            string failure = null;
            source.Load("shared", (value, error) => { calls++; failure = error; });
            yield return null;
            source.Dispose();
            double deadline = UnityEditor.EditorApplication.timeSinceStartup + 30;
            while (!source.IsQuiescent && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(source.IsQuiescent, Is.True);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(failure, Is.EqualTo("LOAD_CANCELED"));
            Assert.That(source.LoadedBundles, Is.Zero);
            Assert.That(source.ReleasedBundles, Is.Zero);
            Assert.That(source.ActiveVerifications, Is.Zero);
        }
    }
}
