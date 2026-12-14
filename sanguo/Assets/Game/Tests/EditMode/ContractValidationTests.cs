using System.Linq;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public class ContractValidationTests
    {
        private MapAuthoring source;

        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "test-map";
            source.boundsUV = new Rect(-16, 0, 16, 16);
            source.chunks.Add(new ChunkDefinition { chunkId = "-1:0", coordXY = new Vector2Int(-1, 0), boundsUV = source.boundsUV });
        }

        [TearDown]
        public void TearDown() { Object.DestroyImmediate(source); }

        [Test]
        public void NegativeCoordinates_ResolveOwningChunkByFloor()
        {
            source.terrainCells.Add(new TerrainCell { coord = new Vector2Int(-1, 0) });
            Assert.That(ContractValidation.Validate(source), Is.Empty);
        }

        [Test]
        public void DuplicateModuleId_IsRejectedWithObjectLocation()
        {
            source.moduleInstances.Add(new ModuleInstance { instanceId = "rock-1", owningChunkId = "-1:0" });
            source.moduleInstances.Add(new ModuleInstance { instanceId = "rock-1", owningChunkId = "-1:0" });
            Assert.That(ContractValidation.Validate(source).Any(x => x.code == "DUPLICATE_ID" && x.objectId == "rock-1"), Is.True);
        }

        [Test]
        public void UnversionedSourceEdit_InvalidatesSnapshotByHash()
        {
            var snapshot = ScriptableObject.CreateInstance<MapDefinition>();
            try
            {
                snapshot.mapId = source.mapId;
                snapshot.compilerVersion = MapCompiler.Version;
                snapshot.sourceHash = ContractValidation.SourceHash(source);
                Assert.That(ContractValidation.IsCurrent(source, snapshot), Is.True);
                source.terrainCells.Add(new TerrainCell { coord = new Vector2Int(-1, 0), road = RoadKind.Stone });
                Assert.That(ContractValidation.IsCurrent(source, snapshot), Is.False);
            }
            finally { Object.DestroyImmediate(snapshot); }
        }

        private static string Hash(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
            return System.BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static void ArtFiles(bool identical, System.Action<ArtAssetRecord, string> check)
        {
            string ownedBase = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.tmp/art-contract-tests"));
            string folder = Path.Combine(ownedBase, System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "raw.bin"), "source pixels");
                File.WriteAllText(Path.Combine(folder, "runtime.bin"), identical ? "source pixels" : "derived atlas");
                var record = new ArtAssetRecord
                {
                    assetId = "frame", familyId = "unit", prompt = "recorded prompt",
                    toolMode = "built_in_image_gen", canvasPx = new Vector2Int(4, 4),
                    pixelsPerUnit = 64, pivot = new Vector2(.5f, .5f), alphaMode = "straight-alpha",
                    rawPath = "raw.bin", runtimePath = "runtime.bin", fileHash = Hash(Path.Combine(folder, "raw.bin"))
                };
                check(record, folder);
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(folder)) != ownedBase)
                    throw new System.InvalidOperationException("Test cleanup boundary changed");
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void LegacyCopiedArt_UsesSharedHashWhenOverridesAreAbsent()
        {
            ArtFiles(true, (record, root) => Assert.That(ContractValidation.ValidateArt(record, root), Is.Empty));
        }

        [Test]
        public void LegacyDistinctFiles_StillFailWithoutAnExplicitDerivedHash()
        {
            ArtFiles(false, (record, root) => Assert.That(ContractValidation.ValidateArt(record, root), Does.Contain("HASH_MISMATCH: runtime.bin")));
        }

        [Test]
        public void DerivedArt_IndependentHashesSurviveJsonRoundTrip()
        {
            ArtFiles(false, (record, root) =>
            {
                record.rawFileHash = record.fileHash;
                record.runtimeFileHash = Hash(Path.Combine(root, record.runtimePath));
                record.fileHash = record.runtimeFileHash;
                var restored = JsonUtility.FromJson<ArtAssetRecord>(JsonUtility.ToJson(record));
                Assert.That(restored.rawFileHash, Is.EqualTo(record.rawFileHash));
                Assert.That(restored.runtimeFileHash, Is.EqualTo(record.runtimeFileHash));
                Assert.That(ContractValidation.ValidateArt(restored, root), Is.Empty);
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DerivedArt_TamperingEitherFileIsRejected(bool raw)
        {
            ArtFiles(false, (record, root) =>
            {
                record.rawFileHash = record.fileHash;
                record.runtimeFileHash = Hash(Path.Combine(root, record.runtimePath));
                string path = raw ? record.rawPath : record.runtimePath;
                File.AppendAllText(Path.Combine(root, path), "tampered");
                Assert.That(ContractValidation.ValidateArt(record, root), Is.EqualTo(new[] { "HASH_MISMATCH: " + path }));
            });
        }

        [Test]
        public void SharedPath_DoesNotSkipTheRuntimeRoleHash()
        {
            ArtFiles(true, (record, root) =>
            {
                record.runtimePath = record.rawPath;
                record.runtimeFileHash = new string('0', 64);
                Assert.That(ContractValidation.ValidateArt(record, root), Is.EqualTo(new[] { "HASH_MISMATCH: raw.bin" }));
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DerivedArt_OneOverrideUsesSharedHashForTheOtherFile(bool rawOverride)
        {
            ArtFiles(false, (record, root) =>
            {
                string runtimeHash = Hash(Path.Combine(root, record.runtimePath));
                if (rawOverride) { record.rawFileHash = record.fileHash; record.fileHash = runtimeHash; }
                else record.runtimeFileHash = runtimeHash;
                Assert.That(ContractValidation.ValidateArt(record, root), Is.Empty);
            });
        }

        [Test]
        public void MissingArtFilesAndPrompt_CannotPassImportValidation()
        {
            var record = new ArtAssetRecord { assetId = "test", familyId = "test" };
            var issues = ContractValidation.ValidateArt(record, Application.dataPath);
            Assert.That(issues, Does.Contain("MISSING_PROMPT"));
            Assert.That(issues, Does.Contain("MISSING_FILE"));
        }
    }
}
