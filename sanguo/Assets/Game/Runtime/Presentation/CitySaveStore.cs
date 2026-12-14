using System;
using System.Security.Cryptography;
using System.Text;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Presentation
{
    [Serializable]
    public sealed class CitySave
    {
        public PlayerWorldPoint point;
        public CityLayoutV2 layout;
        public long sequence;
        public string operation;
    }

    public sealed class CitySaveStore
    {
        public const string Legacy = "FourBiomesWorld.city.v1";
        public const string Prefix = "FourBiomesWorld.city.v2.";
        private const string Marker = Prefix + "migrated";
        private readonly ICityStorage storage;
        private readonly HexHomeLayout rules;
        private bool writing;

        [Serializable]
        private sealed class Commit
        {
            public string slot, checksum, operation;
            public long sequence;
            public int anchorRevision, layoutRevision;
        }

        public CitySaveStore(ICityStorage storage, HexHomeLayout rules)
        {
            this.storage = storage;
            this.rules = rules;
        }

        private static string Digest(string json)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(json)));
        }

        private bool Valid(CitySave value) => value?.point != null && value.point.Valid &&
            value.point.cityId == "player" && rules.Valid(value.layout);

        private static T Parse<T>(string json) where T : class
        {
            try { return JsonUtility.FromJson<T>(json); }
            catch (ArgumentException) { return null; }
        }

        private CitySave Read(string slot, bool committed, out bool suspicious)
        {
            suspicious = false;
            string key = Prefix + slot;
            if (!storage.HasKey(key)) return null;
            string raw = storage.GetString(key);
            var value = Parse<CitySave>(raw);
            if (!Valid(value) || value.sequence <= 0 || string.IsNullOrEmpty(value.operation))
            {
                suspicious = true;
                return null;
            }
            if (!committed) return null;
            var commit = Parse<Commit>(storage.GetString(Prefix + "commit." + slot));
            if (commit == null || commit.slot != slot || commit.sequence != value.sequence ||
                commit.operation != value.operation || commit.checksum != Digest(raw) ||
                commit.anchorRevision != value.point.anchorRevision ||
                commit.layoutRevision != value.layout.layoutRevision) return null;
            return value;
        }

        private void EnsureMarker()
        {
            if (storage.HasKey(Marker)) return;
            storage.SetString(Marker, "1");
            storage.Save();
        }

        public SaveSource Load(out CitySave save, bool repairMarker = true)
        {
            bool a = storage.HasKey(Prefix + "commit.A"), b = storage.HasKey(Prefix + "commit.B");
            var first = Read("A", a, out bool suspectA);
            var second = Read("B", b, out bool suspectB);
            save = (first?.sequence ?? 0) > (second?.sequence ?? 0) ? first : second;
            var source = CitySavePolicy.Select(save != null, a || b, storage.HasKey(Marker),
                suspectA || suspectB, storage.HasKey(Legacy));
            if (repairMarker && save != null) EnsureMarker();
            return source;
        }

        public CityError Publish(CitySave candidate, long expectedSequence, string operation, out CitySave published)
        {
            published = null;
            if (writing || string.IsNullOrWhiteSpace(operation) || !Valid(candidate)) return CityError.Configuration;
            writing = true;
            try
            {
                var source = Load(out var current, false);
                if (source == SaveSource.Recover) return CityError.RecoveryRequired;
                if (current != null && current.operation == operation)
                {
                    published = current;
                    return CityError.None;
                }
                if ((current?.sequence ?? 0) != expectedSequence) return CityError.Stale;
                long next = checked(expectedSequence + 1);
                string slot = next % 2 == 1 ? "A" : "B";
                var data = new CitySave { sequence = next, operation = operation,
                    point = candidate.point, layout = candidate.layout };
                string raw = JsonUtility.ToJson(data);
                storage.SetString(Prefix + slot, raw);
                storage.Save();
                if (storage.GetString(Prefix + slot) != raw || !Valid(Parse<CitySave>(raw))) return CityError.Storage;
                var record = new Commit { slot = slot, sequence = next, operation = operation,
                    anchorRevision = data.point.anchorRevision, layoutRevision = data.layout.layoutRevision,
                    checksum = Digest(raw) };
                storage.SetString(Prefix + "commit." + slot, JsonUtility.ToJson(record));
                storage.Save();
                var read = Read(slot, true, out _);
                if (read?.sequence != next || read.operation != operation) return CityError.Storage;
                EnsureMarker();
                published = read;
                return CityError.None;
            }
            catch (Exception failure)
            {
                // A write can have reached the store even when the acknowledgement was lost.
                Debug.LogWarning("City save interrupted: " + failure.Message);
                try
                {
                    Load(out var read, false);
                    if (read != null && read.sequence == expectedSequence + 1 && read.operation == operation)
                    {
                        published = read;
                        return CityError.None;
                    }
                }
                catch (Exception) { return CityError.RecoveryRequired; }
                return CityError.Storage;
            }
            finally { writing = false; }
        }
    }
}
