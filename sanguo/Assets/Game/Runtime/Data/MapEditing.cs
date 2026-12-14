using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    public static class MapEditing
    {
        public static string ChunkId(Vector2Int coord) => $"chunk:{coord.x}:{coord.y}";
        public static Vector2Int ChunkCoord(Vector2 uv, int size)
        {
            return new Vector2Int(Mathf.FloorToInt(uv.x / size), Mathf.FloorToInt(uv.y / size));
        }

        public static bool Contains(MapAuthoring source, Vector2Int cell)
        {
            Vector2Int chunkCoord = ChunkCoord(cell, source.chunkSizeUV);
            return source.chunks.Exists(x => x.coordXY == chunkCoord);
        }

        public static bool AddChunk(MapAuthoring source, Vector2Int coord)
        {
            if (source.chunkSizeUV <= 0)
                throw new ArgumentException("Chunk size must be positive.");
            if (source.chunks.Exists(x => x.coordXY == coord))
                return false;
            int size = source.chunkSizeUV;
            source.chunks.Add(new ChunkDefinition { chunkId = ChunkId(coord), coordXY = coord, boundsUV = new Rect(coord.x * size, coord.y * size, size, size), contentRevision = 1 });
            for (int u = coord.x * size; u < (coord.x + 1) * size; u++)
                for (int v = coord.y * size; v < (coord.y + 1) * size; v++)
                    source.terrainCells.Add(new TerrainCell { coord = new Vector2Int(u, v), terrain = TerrainKind.Grass });
            RebuildChunkMetadata(source);
            Touch(source);
            return true;
        }

        public static bool Paint(MapAuthoring source, Vector2Int coord, TerrainKind? terrain, RoadKind? road)
        {
            int index = source.terrainCells.FindIndex(x => x.coord == coord);
            if (index < 0)
                return false;
            TerrainCell cell = source.terrainCells[index];
            if (terrain.HasValue)
                cell.terrain = terrain.Value;
            if (road.HasValue)
                cell.road = road.Value;
            source.terrainCells[index] = cell;
            Touch(source);
            return true;
        }

        public static int FillRect(MapAuthoring source, Vector2Int a, Vector2Int b, TerrainKind? terrain, RoadKind? road)
        {
            int count = 0;
            for (int u = Mathf.Min(a.x, b.x); u <= Mathf.Max(a.x, b.x); u++)
                for (int v = Mathf.Min(a.y, b.y); v <= Mathf.Max(a.y, b.y); v++)
                    if (Paint(source, new Vector2Int(u, v), terrain, road))
                        count++;
            return count;
        }

        public static int FloodFill(MapAuthoring source, Vector2Int start, TerrainKind? terrain, RoadKind? road)
        {
            var cells = new Dictionary<Vector2Int, int>();
            for (int i = 0; i < source.terrainCells.Count; i++)
                cells[source.terrainCells[i].coord] = i;
            if (!cells.TryGetValue(start, out int originalIndex))
                return 0;
            TerrainCell original = source.terrainCells[originalIndex];
            TerrainKind previousTerrain = original.terrain;
            RoadKind previousRoad = original.road;
            var queue = new Queue<Vector2Int>();
            var visited = new HashSet<Vector2Int>();
            queue.Enqueue(start);
            int count = 0;
            while (queue.Count > 0)
            {
                Vector2Int coord = queue.Dequeue();
                if (!visited.Add(coord) || !cells.TryGetValue(coord, out int index))
                    continue;
                TerrainCell cell = source.terrainCells[index];
                if (terrain.HasValue && cell.terrain != previousTerrain)
                    continue;
                if (road.HasValue && cell.road != previousRoad)
                    continue;
                if (terrain.HasValue)
                    cell.terrain = terrain.Value;
                if (road.HasValue)
                    cell.road = road.Value;
                source.terrainCells[index] = cell;
                count++;
                queue.Enqueue(coord + Vector2Int.up);
                queue.Enqueue(coord + Vector2Int.down);
                queue.Enqueue(coord + Vector2Int.left);
                queue.Enqueue(coord + Vector2Int.right);
            }

            if (count > 0)
                Touch(source);
            return count;
        }

        public static ModuleInstance PlaceModule(MapAuthoring source, ModuleKind kind, Vector2 position, Vector2 size, int orientation)
        {
            position = SnapModule(source, kind, position, size);
            var coord = ChunkCoord(position, source.chunkSizeUV);
            if (!source.chunks.Exists(x => x.coordXY == coord))
                return null;
            var instance = new ModuleInstance
            {
                instanceId = Guid.NewGuid().ToString("N"),
                moduleId = kind.ToString().ToLowerInvariant(),
                kind = kind,
                positionUVH = new Vector3(position.x, position.y, 0),
                sizeUV = size,
                orientationVariant = orientation,
                owningChunkId = ChunkId(coord)
            };
            source.moduleInstances.Add(instance);
            RebuildChunkMetadata(source);
            Touch(source);
            return instance;
        }

        public static ModuleInstance PlaceProp(MapAuthoring source, PropDefinition definition, Vector2 position)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));
            var errors = definition.Validate();
            if (errors.Count != 0)
                throw new ArgumentException(string.Join("; ", errors));
            ModuleInstance instance = PlaceModule(source, definition.footprint.kind, position, definition.defaultSizeUV, definition.footprint.orientationVariant);
            if (instance == null)
                return null;
            ApplyPropDefinition(instance, definition);
            RebuildChunkMetadata(source);
            return instance;
        }

        public static void ApplyPropDefinition(ModuleInstance instance, PropDefinition definition)
        {
            var errors = definition.Validate();
            if (errors.Count != 0)
                throw new ArgumentException(string.Join("; ", errors));
            if (instance.kind != definition.footprint.kind)
                throw new ArgumentException("Prop definition kind must match module");
            instance.moduleId = definition.footprint.definitionId;
            instance.hasPropFootprint = true;
            instance.propFootprint = definition.footprint.Copy();
            instance.orientationVariant = definition.footprint.orientationVariant;
        }

        public static ModuleInstance DuplicateModule(MapAuthoring source, ModuleInstance original, Vector2 position)
        {
            var copy = PlaceModule(source, original.kind, position, original.sizeUV, original.orientationVariant);
            if (copy == null)
                return null;
            copy.moduleId = original.moduleId;
            copy.hasPropFootprint = original.hasPropFootprint;
            copy.propFootprint = original.propFootprint == null ? new PropFootprintSnapshot() : original.propFootprint.Copy();
            return copy;
        }

        public static Vector2 SnapModule(MapAuthoring source, ModuleKind kind, Vector2 position, Vector2 size, string ignoreId = null, float distance = 0.35f)
        {
            if (kind != ModuleKind.Wall && kind != ModuleKind.Gate && kind != ModuleKind.Stair)
                return position;
            Rect placed = new Rect(position - size * 0.5f, size);
            Vector2 best = position;
            float closest = distance + 0.00001f;
            foreach (ModuleInstance existing in source.moduleInstances)
            {
                if (existing.instanceId == ignoreId || (existing.kind != ModuleKind.Wall && existing.kind != ModuleKind.Gate && existing.kind != ModuleKind.Stair))
                    continue;
                Rect target = MapCompiler.Bounds(existing);
                float overlapV = Mathf.Min(placed.yMax, target.yMax) - Mathf.Max(placed.yMin, target.yMin);
                float overlapU = Mathf.Min(placed.xMax, target.xMax) - Mathf.Max(placed.xMin, target.xMin);
                if (overlapV >= 0.36f)
                    foreach (float delta in new[]
                    {
                        target.xMin - placed.xMax,
                        target.xMax - placed.xMin
                    }

                    )
                        if (Mathf.Abs(delta) < closest)
                        {
                            closest = Mathf.Abs(delta);
                            best = position + new Vector2(delta, 0);
                        }

                if (overlapU >= 0.36f)
                    foreach (float delta in new[]
                    {
                        target.yMin - placed.yMax,
                        target.yMax - placed.yMin
                    }

                    )
                        if (Mathf.Abs(delta) < closest)
                        {
                            closest = Mathf.Abs(delta);
                            best = position + new Vector2(0, delta);
                        }
            }

            return best;
        }

        public static void Touch(MapAuthoring source)
        {
            source.sourceRevision++;
            source.worldRevision++;
            foreach (ChunkDefinition chunk in source.chunks)
                chunk.contentRevision++;
        }

        public static void RebuildChunkMetadata(MapAuthoring source)
        {
            if (source.chunks.Count == 0)
            {
                source.boundsUV = Rect.zero;
                return;
            }

            Vector2 minimum = source.chunks[0].boundsUV.min;
            Vector2 maximum = source.chunks[0].boundsUV.max;
            foreach (ChunkDefinition chunk in source.chunks)
            {
                minimum = Vector2.Min(minimum, chunk.boundsUV.min);
                maximum = Vector2.Max(maximum, chunk.boundsUV.max);
                chunk.neighborIds.Clear();
                foreach (Vector2Int offset in new[]
                {
                    Vector2Int.up,
                    Vector2Int.down,
                    Vector2Int.left,
                    Vector2Int.right
                }

                )
                {
                    Vector2Int neighbor = chunk.coordXY + offset;
                    if (source.chunks.Exists(x => x.coordXY == neighbor))
                        chunk.neighborIds.Add(ChunkId(neighbor));
                }
            }

            source.boundsUV = Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
            foreach (ModuleInstance module in source.moduleInstances)
            {
                module.owningChunkId = ChunkId(ChunkCoord(module.positionUVH, source.chunkSizeUV));
                module.overlappedChunkIds.Clear();
                var bounds = new Rect((Vector2)module.positionUVH - module.sizeUV * 0.5f, module.sizeUV);
                foreach (ChunkDefinition chunk in source.chunks)
                    if (chunk.boundsUV.Overlaps(bounds))
                        module.overlappedChunkIds.Add(chunk.chunkId);
            }
        }
    }
}
