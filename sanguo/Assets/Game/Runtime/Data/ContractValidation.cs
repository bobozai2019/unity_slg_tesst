using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Sanguo.Presentation;
using UnityEngine;

namespace Sanguo.Data
{
    public static class ContractValidation
    {
        public static string SourceHash(MapAuthoring source)
        {
            // JSON contains only serialized contract fields; excludes Unity instance IDs/name.
            using var sha = SHA256.Create();
            string body = JsonUtility.ToJson(source);
            if (source.SingleLayer)
            {
                var text = new StringBuilder(body);
                text.Append(System.FormattableString.Invariant(
                    $"|single-layer-v1|{MapCompiler.Version}|{GridSpec.World.Revision}|{source.worldOrigin.x:F5},{source.worldOrigin.y:F5}"));
                if (source.terrace != null) text.Append(source.terrace.Signature);
                foreach (var city in (source.systemCities ?? Array.Empty<SystemCityGeometry>()).OrderBy(c => c.Definition.cityId, StringComparer.Ordinal))
                    text.Append('|').Append(city.Signature);
                body = text.ToString();
            }
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(body));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        public static bool IsCurrent(MapAuthoring source, MapDefinition snapshot)
        {
            return source != null && snapshot != null && snapshot.mapId == source.mapId && snapshot.compilerVersion == MapCompiler.Version && snapshot.sourceRevision == source.sourceRevision && snapshot.sourceHash == SourceHash(source) && snapshot.worldRevision == source.worldRevision && snapshot.validationIssues.Count == 0;
        }

        public static List<ValidationIssue> Validate(MapAuthoring source)
        {
            var issues = new List<ValidationIssue>();
            if (string.IsNullOrWhiteSpace(source.mapId))
                Add(issues, "MISSING_ID", "map", "mapId is required");
            if (source.projectionProfileId != ObliqueProjection.ProfileId)
                Add(issues, "INVALID_PROJECTION", "map", "Unknown projection profile");
            if (source.chunkSizeUV <= 0)
                Add(issues, "INVALID_CHUNK_SIZE", "map", "Chunk size must be positive");
            var chunkIds = new HashSet<string>();
            var chunkCoords = new HashSet<Vector2Int>();
            foreach (ChunkDefinition chunk in source.chunks)
            {
                if (string.IsNullOrEmpty(chunk.chunkId) || !chunkIds.Add(chunk.chunkId))
                    Add(issues, "DUPLICATE_ID", chunk.chunkId, "Chunk ID missing or duplicated");
                if (!chunkCoords.Add(chunk.coordXY))
                    Add(issues, "DUPLICATE_CHUNK_COORD", chunk.chunkId, "Chunk coordinate duplicated");
                Rect expected = new Rect(chunk.coordXY.x * source.chunkSizeUV, chunk.coordXY.y * source.chunkSizeUV, source.chunkSizeUV, source.chunkSizeUV);
                if (!float.IsFinite(chunk.boundsUV.x) || !float.IsFinite(chunk.boundsUV.y) || !float.IsFinite(chunk.boundsUV.width) || !float.IsFinite(chunk.boundsUV.height) || Vector2.Distance(chunk.boundsUV.min, expected.min) > 0.001f || Vector2.Distance(chunk.boundsUV.size, expected.size) > 0.001f)
                    Add(issues, "INVALID_CHUNK_BOUNDS", chunk.chunkId, "Chunk bounds must match its fixed-size logical coordinate");
            }

            var instanceIds = new HashSet<string>();
            foreach (ModuleInstance module in source.moduleInstances)
            {
                if (!Enum.IsDefined(typeof(ModuleKind), module.kind))
                    Add(issues, "INVALID_MODULE_KIND", module.instanceId, "Unknown module kind");
                if (module.hasPropFootprint)
                {
                    if (module.propFootprint == null)
                        Add(issues, "INVALID_PROP_FOOTPRINT", module.instanceId, "Missing copied footprint");
                    else
                        foreach (string error in module.propFootprint.Validate())
                            Add(issues, "INVALID_PROP_FOOTPRINT", module.instanceId, error);
                    if (module.propFootprint != null && (module.propFootprint.definitionId != module.moduleId || module.propFootprint.kind != module.kind || module.propFootprint.orientationVariant != module.orientationVariant))
                        Add(issues, "PROP_DEFINITION_MISMATCH", module.instanceId, "Module must match its copied footprint identity, kind and approved orientation");
                }

                if (string.IsNullOrEmpty(module.instanceId) || !instanceIds.Add(module.instanceId))
                    Add(issues, "DUPLICATE_ID", module.instanceId, "Instance ID missing or duplicated");
                if (!ObliqueProjection.IsFinite(module.positionUVH))
                    Add(issues, "NON_FINITE", module.instanceId, "Invalid module position");
                if (module.sizeUV.x <= 0 || module.sizeUV.y <= 0 || !float.IsFinite(module.sizeUV.x) || !float.IsFinite(module.sizeUV.y))
                    Add(issues, "INVALID_SIZE", module.instanceId, "Module size must be finite and positive");
                if (!chunkIds.Contains(module.owningChunkId ?? ""))
                    Add(issues, "MISSING_OWNER", module.instanceId, "Owning chunk must exist");
                if (source.chunkSizeUV > 0 && ObliqueProjection.IsFinite(module.positionUVH) && module.sizeUV.x > 0 && module.sizeUV.y > 0 && float.IsFinite(module.sizeUV.x) && float.IsFinite(module.sizeUV.y))
                {
                    Vector2Int coord = MapEditing.ChunkCoord(module.positionUVH, source.chunkSizeUV);
                    ChunkDefinition owner = source.chunks.Find(x => x.coordXY == coord);
                    if (owner == null || owner.chunkId != module.owningChunkId)
                        Add(issues, "INVALID_OWNER", module.instanceId, "Owning chunk must contain the module anchor; rebuild chunk metadata after moving it");
                    var overlaps = new HashSet<string>();
                    foreach (ChunkDefinition chunk in source.chunks)
                        if (chunk.boundsUV.Overlaps(MapCompiler.Bounds(module)))
                            overlaps.Add(chunk.chunkId);
                    if (module.overlappedChunkIds == null || module.overlappedChunkIds.Count != overlaps.Count || !overlaps.SetEquals(module.overlappedChunkIds))
                        Add(issues, "INVALID_CHUNK_REFERENCES", module.instanceId, "Overlapped chunk references must match the module footprint exactly");
                }

                if (module.overlappedChunkIds == null)
                    continue;
                foreach (string overlap in module.overlappedChunkIds)
                    if (!chunkIds.Contains(overlap))
                        Add(issues, "MISSING_CHUNK", module.instanceId, "Overlapped chunk must exist: " + overlap);
            }

            var cells = new HashSet<Vector2Int>();
            foreach (NavigationSurface surface in source.authoredSurfaces)
            {
                bool invalid = string.IsNullOrWhiteSpace(surface.surfaceId) || surface.walkPolygonUV == null || surface.walkPolygonUV.Count < 3 || surface.heightModel == null || !float.IsFinite(surface.heightModel.baseHeight) || !float.IsFinite(surface.heightModel.slopeUV.x) || !float.IsFinite(surface.heightModel.slopeUV.y);
                if (!invalid)
                    foreach (Vector2 point in surface.walkPolygonUV)
                        invalid |= !float.IsFinite(point.x) || !float.IsFinite(point.y);
                if (invalid)
                    Add(issues, "INVALID_SURFACE", surface.surfaceId, "Surface needs a finite polygon and continuous finite height model");
            }

            foreach (TerrainCell cell in source.terrainCells)
            {
                if (!Enum.IsDefined(typeof(TerrainKind), cell.terrain) || !Enum.IsDefined(typeof(RoadKind), cell.road))
                    issues.Add(new ValidationIssue { code = "INVALID_TERRAIN_KIND", objectId = cell.coord.ToString(), positionUVH = new Vector3(cell.coord.x + 0.5f, cell.coord.y + 0.5f, 0), reason = "Unknown terrain or road value; existing serialized water remains value 2" });
                if (!cells.Add(cell.coord))
                    Add(issues, "DUPLICATE_CELL", cell.coord.ToString(), "Terrain cell duplicated");
                if (source.chunkSizeUV > 0)
                {
                    var chunkCoord = new Vector2Int(Mathf.FloorToInt((float)cell.coord.x / source.chunkSizeUV), Mathf.FloorToInt((float)cell.coord.y / source.chunkSizeUV));
                    if (!chunkCoords.Contains(chunkCoord))
                        Add(issues, "OUTSIDE_MAP", cell.coord.ToString(), "Terrain has no chunk");
                }
            }

            foreach (ValidationIssue issue in issues)
            {
                ModuleInstance module = source.moduleInstances.Find(x => x.instanceId == issue.objectId);
                if (module != null && ObliqueProjection.IsFinite(module.positionUVH))
                    issue.positionUVH = module.positionUVH;
            }

            return issues;
        }

        public static List<string> ValidateArt(ArtAssetRecord record, string repositoryRoot)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(record.assetId) || string.IsNullOrWhiteSpace(record.familyId))
                errors.Add("MISSING_ID");
            if (record.toolMode != "built_in_image_gen")
                errors.Add("INVALID_TOOL_MODE");
            if (string.IsNullOrWhiteSpace(record.prompt))
                errors.Add("MISSING_PROMPT");
            if (record.canvasPx.x <= 0 || record.canvasPx.y <= 0 || record.pixelsPerUnit <= 0 || !float.IsFinite(record.pixelsPerUnit))
                errors.Add("INVALID_DIMENSIONS");
            if (record.pivot.x < 0 || record.pivot.y < 0 || record.pivot.x > 1 || record.pivot.y > 1)
                errors.Add("INVALID_PIVOT");
            if (record.alphaMode != "opaque" && record.alphaMode != "straight-alpha")
                errors.Add("INVALID_ALPHA_MODE");
            string[] artifactPaths = { record.rawPath, record.runtimePath };
            for (int artifactIndex = 0; artifactIndex < artifactPaths.Length; artifactIndex++)
            {
                string relativePath = artifactPaths[artifactIndex];
                if (string.IsNullOrWhiteSpace(relativePath))
                {
                    errors.Add("MISSING_FILE");
                    continue;
                }

                string path = Path.GetFullPath(Path.Combine(repositoryRoot, relativePath));
                if (!path.StartsWith(Path.GetFullPath(repositoryRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("OUTSIDE_REPOSITORY");
                    continue;
                }

                if (!File.Exists(path))
                {
                    errors.Add("MISSING_FILE: " + relativePath);
                    continue;
                }

                using var sha = SHA256.Create();
                using var stream = File.OpenRead(path);
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                string declaredHash = artifactIndex == 0 ? record.rawFileHash : record.runtimeFileHash;
                string expectedHash = string.IsNullOrWhiteSpace(declaredHash) ? record.fileHash : declaredHash;
                if (hash != expectedHash)
                    errors.Add("HASH_MISMATCH: " + relativePath);
            }

            return errors;
        }

        private static void Add(List<ValidationIssue> issues, string code, string id, string reason)
        {
            issues.Add(new ValidationIssue { code = code, objectId = id, reason = reason });
        }
    }
}
