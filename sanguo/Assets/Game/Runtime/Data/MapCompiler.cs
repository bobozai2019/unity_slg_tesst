using System.Collections.Generic;
using UnityEngine;
using Sanguo.Navigation;

namespace Sanguo.Data
{
    public static class MapCompiler
    {
        public const float WallHeight = 4f;
        public const int Version = 4;
        public static MapDefinition Build(MapAuthoring source, MapCompilationCache cache = null, FourBiomesGrid worldGrid = null)
        {
            var output = ScriptableObject.CreateInstance<MapDefinition>();
            // Deep-copy the common serialized fields; the snapshot must never alias editable lists.
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), output);
            output.compilerVersion = Version;
            output.sourceHash = ContractValidation.SourceHash(source);
            output.validationIssues = ContractValidation.Validate(source);
            output.surfaces = new List<NavigationSurface>();
            output.obstacles = new List<ObstacleDefinition>();
            output.connectors = new List<ConnectorDefinition>();
            if (output.validationIssues.Count > 0)
                return output;
            output.surfaces.Add(new NavigationSurface { surfaceId = "ground", role = SurfaceRole.Ground, walkPolygonUV = Rectangle(source.boundsUV) });
            foreach (NavigationSurface surface in source.authoredSurfaces)
                output.surfaces.Add(JsonUtility.FromJson<NavigationSurface>(JsonUtility.ToJson(surface)));
            foreach (ConnectorDefinition connector in source.authoredConnectors)
                output.connectors.Add(JsonUtility.FromJson<ConnectorDefinition>(JsonUtility.ToJson(connector)));
            cache ??= new MapCompilationCache();
            cache.Compile(source, output);
            // Validate the city, ramps and connectors in the same bounds used by the regional bake.
            worldGrid?.Expand(output);
            if (source.SingleLayer) SingleLayerCompiler.Append(source, output);
            else ConnectSurfaces(output, cache);
            cache.Finish();
            output.buildReport = cache.LastReport;
            var surfaceIds = new HashSet<string>();
            foreach (NavigationSurface surface in output.surfaces)
                if (!surfaceIds.Add(surface.surfaceId))
                    output.validationIssues.Add(new ValidationIssue { code = "DUPLICATE_SURFACE", objectId = surface.surfaceId, reason = "Surface ID duplicated" });
            foreach (ConnectorDefinition connector in output.connectors)
            {
                if (!surfaceIds.Contains(connector.fromSurfaceId) || !surfaceIds.Contains(connector.toSurfaceId) || connector.width <= 0 || !float.IsFinite(connector.width))
                {
                    output.validationIssues.Add(new ValidationIssue { code = "INVALID_CONNECTOR", objectId = connector.connectorId, reason = "Missing surface or nonpositive portal width" });
                    continue;
                }

                NavigationSurface from = output.surfaces.Find(x => x.surfaceId == connector.fromSurfaceId);
                NavigationSurface to = output.surfaces.Find(x => x.surfaceId == connector.toSurfaceId);
                if (!ObliqueFinite(connector.entryUVH) || !ObliqueFinite(connector.exitUVH) || !NavGeometry.Contains(from.walkPolygonUV, connector.entryUVH) || !NavGeometry.Contains(to.walkPolygonUV, connector.exitUVH) || Mathf.Abs(from.heightModel.At(connector.entryUVH) - connector.entryUVH.z) > 0.01f || Mathf.Abs(to.heightModel.At(connector.exitUVH) - connector.exitUVH.z) > 0.01f || Vector3.Distance(connector.entryUVH, connector.exitUVH) > 0.02f)
                    output.validationIssues.Add(new ValidationIssue { code = "INVALID_PORTAL_ENDPOINT", objectId = connector.connectorId, positionUVH = connector.entryUVH, reason = "Portal endpoints must share a boundary point at matching surface heights; add a real surface for a spatial gap." });
                if (connector.allowedProfiles == null || connector.allowedProfiles.Count == 0)
                    output.validationIssues.Add(new ValidationIssue { code = "NO_ALLOWED_PROFILE", objectId = connector.connectorId, reason = "At least one profile is required." });
                connector.chunkIds.Clear();
                foreach (ChunkDefinition chunk in output.chunks)
                    if (chunk.boundsUV.xMin <= connector.entryUVH.x + 0.001f && chunk.boundsUV.xMax >= connector.entryUVH.x - 0.001f && chunk.boundsUV.yMin <= connector.entryUVH.y + 0.001f && chunk.boundsUV.yMax >= connector.entryUVH.y - 0.001f)
                        connector.chunkIds.Add(chunk.chunkId);
            }

            foreach (ValidationIssue issue in output.validationIssues)
            {
                ModuleInstance module = output.moduleInstances.Find(x => (issue.objectId ?? "").StartsWith(x.instanceId));
                if (module != null)
                    issue.positionUVH = module.positionUVH;
            }

            return output;
        }

        private static bool ObliqueFinite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        private static void ConnectSurfaces(MapDefinition output, MapCompilationCache cache)
        {
            foreach (NavigationSurface from in output.surfaces)
            {
                if (from.role != SurfaceRole.WallTop && from.role != SurfaceRole.Stair)
                    continue;
                foreach (NavigationSurface to in output.surfaces)
                {
                    if (to.role != SurfaceRole.WallTop || from.surfaceId == to.surfaceId)
                        continue;
                    if (from.role == SurfaceRole.WallTop && string.CompareOrdinal(from.surfaceId, to.surfaceId) > 0)
                        continue;
                    ConnectorDefinition connector = cache.Connect(from, to);
                    if (connector != null)
                        output.connectors.Add(connector);
                }
            }

            foreach (NavigationSurface stair in output.surfaces)
            {
                if (stair.role != SurfaceRole.Stair)
                    continue;
                bool hasLanding = output.connectors.Exists(x => x.fromSurfaceId == stair.surfaceId || (x.toSurfaceId == stair.surfaceId && x.fromSurfaceId != "ground"));
                if (!hasLanding)
                    output.validationIssues.Add(new ValidationIssue { code = "MISSING_STAIR_LANDING", objectId = stair.surfaceId, reason = "Stair high end must share an edge with a matching wall top" });
            }
        }

        internal static void CompileModule(MapCompilationCache.Geometry output, ModuleInstance module)
        {
            Rect bounds = Bounds(module);
            // A gate has an explicit passage surface. The cutout in ground stays blocked;
            // opening the gate enables its two portals without affecting the wall top.
            if (!module.hasPropFootprint ? module.kind != ModuleKind.Shrub && module.kind != ModuleKind.Banner : module.propFootprint.blocksGround)
                output.obstacles.Add(new ObstacleDefinition { obstacleId = module.instanceId, surfaceIds = new List<string> { "ground" }, polygonUV = !module.hasPropFootprint ? Rectangle(bounds) : PropPolygon(module) });
            if (module.kind == ModuleKind.Wall || module.kind == ModuleKind.Gate)
                output.surfaces.Add(new NavigationSurface { surfaceId = module.instanceId + ":top", role = SurfaceRole.WallTop, walkPolygonUV = Rectangle(bounds), heightModel = new HeightModel { baseHeight = module.positionUVH.z + WallHeight } });
            if (module.kind == ModuleKind.Gate)
            {
                string passage = module.instanceId + ":passage";
                output.surfaces.Add(new NavigationSurface { surfaceId = passage, role = SurfaceRole.GatePassage, walkPolygonUV = Rectangle(bounds), heightModel = new HeightModel { baseHeight = module.positionUVH.z } });
                bool alongU = module.orientationVariant % 2 == 0;
                Vector2 first = alongU ? new Vector2(bounds.center.x, bounds.yMin) : new Vector2(bounds.xMin, bounds.center.y);
                Vector2 second = alongU ? new Vector2(bounds.center.x, bounds.yMax) : new Vector2(bounds.xMax, bounds.center.y);
                foreach (var end in new[]
                {
                    (name: "outside", point: first),
                    (name: "inside", point: second)
                }

                )
                    output.connectors.Add(new ConnectorDefinition { connectorId = module.instanceId + ":" + end.name, fromSurfaceId = "ground", toSurfaceId = passage, gateId = module.instanceId, entryUVH = new Vector3(end.point.x, end.point.y, module.positionUVH.z), exitUVH = new Vector3(end.point.x, end.point.y, module.positionUVH.z), width = alongU ? bounds.width : bounds.height });
            }

            if (module.kind == ModuleKind.Stair)
            {
                bool alongU = module.orientationVariant % 2 == 0;
                float length = alongU ? bounds.width : bounds.height;
                bool reverse = module.orientationVariant >= 2;
                float minimum = alongU ? (reverse ? bounds.xMax : bounds.xMin) : (reverse ? bounds.yMax : bounds.yMin);
                float gradient = WallHeight / length * (reverse ? -1 : 1);
                var slope = alongU ? new Vector2(gradient, 0) : new Vector2(0, gradient);
                output.surfaces.Add(new NavigationSurface { surfaceId = module.instanceId + ":stair", role = SurfaceRole.Stair, walkPolygonUV = Rectangle(bounds), heightModel = new HeightModel { baseHeight = module.positionUVH.z - minimum * gradient, slopeUV = slope } });
                Vector2 entry = alongU ? new Vector2(minimum, bounds.center.y) : new Vector2(bounds.center.x, minimum);
                output.connectors.Add(new ConnectorDefinition { connectorId = module.instanceId + ":entry", fromSurfaceId = "ground", toSurfaceId = module.instanceId + ":stair", entryUVH = new Vector3(entry.x, entry.y, module.positionUVH.z), exitUVH = new Vector3(entry.x, entry.y, module.positionUVH.z), width = alongU ? bounds.height : bounds.width });
            }
        }

        internal static ConnectorDefinition ConnectPair(NavigationSurface from, NavigationSurface to)
        {
            Rect a = PolygonBounds(from.walkPolygonUV);
            Rect b = PolygonBounds(to.walkPolygonUV);
            if (!SharedEdge(a, b, out Vector2 point, out float width))
                return null;
            float fromHeight = from.heightModel.At(point);
            float toHeight = to.heightModel.At(point);
            if (Mathf.Abs(fromHeight - toHeight) > 0.01f)
                return null;
            return new ConnectorDefinition
            {
                connectorId = from.surfaceId + "->" + to.surfaceId,
                fromSurfaceId = from.surfaceId,
                toSurfaceId = to.surfaceId,
                entryUVH = new Vector3(point.x, point.y, fromHeight),
                exitUVH = new Vector3(point.x, point.y, toHeight),
                width = width
            };
        }

        public static Rect Bounds(ModuleInstance module) => new Rect((Vector2)module.positionUVH - module.sizeUV * 0.5f, module.sizeUV);
        public static List<Vector2> PropPolygon(ModuleInstance module)
        {
            var polygon = new List<Vector2>();
            foreach (Vector2 point in module.propFootprint.polygonNormalized)
                polygon.Add((Vector2)module.positionUVH + Vector2.Scale(point, module.sizeUV));
            return polygon;
        }

        public static Rect PolygonBounds(List<Vector2> points)
        {
            if (points.Count == 0)
                return Rect.zero;
            Vector2 minimum = points[0], maximum = points[0];
            foreach (Vector2 point in points)
            {
                minimum = Vector2.Min(minimum, point);
                maximum = Vector2.Max(maximum, point);
            }

            return Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
        }

        public static List<Vector2> Rectangle(Rect bounds) => new()
        {
            bounds.min,
            new Vector2(bounds.xMax, bounds.yMin),
            bounds.max,
            new Vector2(bounds.xMin, bounds.yMax)
        };
        private static bool SharedEdge(Rect a, Rect b, out Vector2 point, out float width)
        {
            float lo = Mathf.Max(a.yMin, b.yMin), hi = Mathf.Min(a.yMax, b.yMax);
            if (hi > lo && (Mathf.Abs(a.xMax - b.xMin) < 0.001f || Mathf.Abs(a.xMin - b.xMax) < 0.001f))
            {
                point = new Vector2(Mathf.Abs(a.xMax - b.xMin) < 0.001f ? a.xMax : a.xMin, (lo + hi) * 0.5f);
                width = hi - lo;
                return true;
            }

            lo = Mathf.Max(a.xMin, b.xMin);
            hi = Mathf.Min(a.xMax, b.xMax);
            if (hi > lo && (Mathf.Abs(a.yMax - b.yMin) < 0.001f || Mathf.Abs(a.yMin - b.yMax) < 0.001f))
            {
                point = new Vector2((lo + hi) * 0.5f, Mathf.Abs(a.yMax - b.yMin) < 0.001f ? a.yMax : a.yMin);
                width = hi - lo;
                return true;
            }

            point = Vector2.zero;
            width = 0;
            return false;
        }
    }
}
