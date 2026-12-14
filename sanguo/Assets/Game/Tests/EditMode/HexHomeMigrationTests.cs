using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexHomeMigrationTests
    {
        private sealed class FaultStore : ICityStorage
        {
            public readonly Dictionary<string, string> values = new();
            public int index, interrupt;
            public string failRead;
            public bool HasKey(string key) => values.ContainsKey(key);
            public string GetString(string key)
            {
                if (key == failRead)
                {
                    failRead = null;
                    throw new System.IO.IOException("Read interrupted");
                }
                return values.TryGetValue(key, out var value) ? value : "";
            }
            private void Boundary()
            {
                if (++index == interrupt) throw new System.IO.IOException("injected");
            }

            public void SetString(string key, string value)
            {
                Boundary();
                values[key] = value;
                Boundary();
            }

            public void Save() => Boundary();
        }

        private sealed class Index : IWorldSiteQuery
        {
            public int version;
            public bool loading, allowSample;

            public SiteResult Check(Vector2 xz, int expected)
            {
                if (loading) return default;
                if (expected != version) return new SiteResult(version, CityError.Stale);
                if (!allowSample && xz.x == 343 && (xz.y == 495 || xz.y == 497))
                    return new SiteResult(version, CityError.Occupied, "sample");
                return new SiteResult(version, CityError.None);
            }
        }

        private const string Prefix = CitySaveStore.Prefix;
        private FaultStore memory;
        private Index sites;
        private PlayerCityLayout initial;
        private HomeSession Start() => new(initial, memory, sites);

        [SetUp]
        public void SetUp()
        {
            memory = new FaultStore();
            sites = new Index();
            initial = JsonUtility.FromJson<PlayerCityLayout>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Game/Content/Shared/PlayerCity/Initial.json").text);
        }

        [Test]
        public void InitialGameNeverWritesBeforeConfirmationAndRetryIsIdempotent()
        {
            var home = Start();
            Assert.IsTrue(home.Ready);
            Assert.IsEmpty(memory.values);
            var next = home.NextLayout();
            Assert.IsTrue(home.Commit(null, next, 0, 0, "first"));
            Assert.IsTrue(home.Commit(null, next, 0, 0, "first"));
            Assert.IsFalse(home.Commit(null, next, 0, 0, "different"));
            Assert.AreEqual(1, Start().State.sequence);
            Assert.IsTrue(memory.HasKey(Prefix + "migrated"));
        }

        [TestCase(495)]
        [TestCase(497)]
        public void LegacyConflictAndStaleIndexNeverPublishUntilRelocated(int z)
        {
            initial.worldX = 343;
            initial.worldZ = z;
            string raw = JsonUtility.ToJson(initial);
            memory.values[CitySaveStore.Legacy] = raw;
            var home = Start();
            Assert.IsTrue(home.NeedsSite);
            Assert.IsTrue(home.NeedsApproval);
            Assert.IsFalse(home.Ready);
            Assert.AreEqual("sample", home.ConflictId);
            string original = JsonUtility.ToJson(home.State.layout);
            var dest = new Vector2(319, 477);
            Assert.IsTrue(home.Preview(dest).Allowed);
            sites.version++;
            Assert.IsFalse(home.Commit(dest, null, 0, 0, "stale"));
            Assert.AreEqual(CityError.Stale, home.Error);
            Assert.AreEqual(1, memory.values.Count);
            home = Start();
            Assert.IsTrue(home.NeedsSite);
            Assert.IsTrue(home.Commit(dest, null, 1, 0, "move"));
            var saved = Start();
            Assert.AreEqual(dest, saved.State.point.anchorXZ);
            Assert.AreEqual(original, JsonUtility.ToJson(saved.State.layout));
            Assert.AreEqual(raw, memory.GetString(CitySaveStore.Legacy));
            Assert.IsFalse(saved.NeedsApproval);
            sites.loading = true;
            Assert.IsFalse(Start().Ready);
        }

        [TestCase(495)]
        [TestCase(497)]
        public void ExistingV2AtSystemCityWaitsForNewAnchor(int z)
        {
            var home = Start();
            var prior = home.State;
            prior.point.anchorXZ = new Vector2(343, z);
            var store = new CitySaveStore(memory, home.Rules);
            Assert.AreEqual(CityError.None, store.Publish(prior, 0, "old-map", out _));
            string raw = memory.GetString(Prefix + "A");
            home = Start();
            Assert.IsFalse(home.Ready);
            Assert.IsFalse(home.Commit(null, null, 0, 1, "invalid"));
            Assert.AreEqual(raw, memory.GetString(Prefix + "A"));
            Assert.IsTrue(home.Commit(new Vector2(327, 477), null, 0, 1, "move"));
            Assert.AreEqual(2, Start().State.sequence);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        public void InterruptedMigrationUsesOnlyCompleteCommit(int boundary)
        {
            string raw = JsonUtility.ToJson(initial);
            memory.values[CitySaveStore.Legacy] = raw;
            memory.interrupt = boundary;
            var home = Start();
            bool published = home.Commit(null, null, 0, 0, "migration");
            memory.interrupt = 0;
            var reboot = Start();
            Assert.AreEqual(boundary >= 5, published);
            Assert.AreEqual(published ? 1 : 0, reboot.State.sequence);
            Assert.AreEqual(!published, reboot.NeedsApproval);
            Assert.AreEqual(raw, memory.GetString(CitySaveStore.Legacy));
            Assert.AreEqual(published, memory.HasKey(Prefix + "migrated"));
        }

        [Test]
        public void FallbackNeverRestoresStaleLegacyAfterBothSlotsBreak()
        {
            var home = Start();
            Assert.IsTrue(home.Commit(null, home.NextLayout(), 0, 0, "a"));
            Assert.IsTrue(home.Commit(null, home.NextLayout(), 0, 1, "b"));
            Assert.AreEqual(2, Start().State.sequence);
            memory.values[Prefix + "B"] = "{}";
            Assert.AreEqual(1, Start().State.sequence);
            memory.values[Prefix + "commit.A"] = "{}";
            memory.values[CitySaveStore.Legacy] = JsonUtility.ToJson(initial);
            Assert.AreEqual(CityError.RecoveryRequired, Start().Error);
        }

        [TestCase("A", false)]
        [TestCase("commit.A", true)]
        public void ReadBackFailureResolvesAgainstCommit(string key, bool confirmed)
        {
            var home = Start();
            memory.failRead = Prefix + key;
            Assert.AreEqual(confirmed, home.Commit(null, home.NextLayout(), 0, 0, "check"));
            Assert.AreEqual(confirmed ? 1 : 0, Start().State.sequence);
        }

        [Test]
        public void NewOccupationAfterPreviewLeavesOriginalLocationAndLayout()
        {
            var home = Start();
            var target = new Vector2(343, 495);
            sites.allowSample = true;
            Assert.IsTrue(home.Preview(target).Allowed);
            sites.allowSample = false;
            Assert.IsFalse(home.Commit(target, null, 0, 0, "blocked"));
            Assert.AreEqual(CityError.Occupied, home.Error);
            Assert.AreEqual(new Vector2(327, 477), home.State.point.anchorXZ);
            Assert.IsEmpty(memory.values);
        }

        [Test]
        public void InvalidLegacyLeavesOriginalUntouched()
        {
            memory.values[CitySaveStore.Legacy] = "{bad";
            Assert.AreEqual(CityError.RecoveryRequired, Start().Error);
            Assert.AreEqual(1, memory.values.Count);
        }
    }
}
