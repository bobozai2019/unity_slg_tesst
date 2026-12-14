using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    // Dense worlds avoid a second hash table containing millions of coordinate keys.
    // Sparse/remote chunks retain bounded storage and the same missing-cell semantics.
    internal sealed class TerrainCellIndex
    {
        private readonly IReadOnlyList<TerrainCell> cells;
        private readonly int[] dense;
        private readonly Dictionary<Vector2Int, int> sparse;
        private readonly int originU, originV, width, height;
        private readonly FourBiomesGrid grid;
        internal TerrainCellIndex(FourBiomesGrid grid)
        {
            this.grid=grid;
        }

        internal bool UsesDenseStorage => dense != null;

        internal TerrainCellIndex(IReadOnlyList<TerrainCell> source)
        {
            cells = source;
            if (source.Count == 0) { sparse = new(); return; }
            int minU = int.MaxValue, minV = int.MaxValue, maxU = int.MinValue, maxV = int.MinValue;
            foreach (TerrainCell cell in source)
            {
                minU = System.Math.Min(minU, cell.coord.x); minV = System.Math.Min(minV, cell.coord.y);
                maxU = System.Math.Max(maxU, cell.coord.x); maxV = System.Math.Max(maxV, cell.coord.y);
            }
            long columns = (long)maxU - minU + 1, rows = (long)maxV - minV + 1;
            // Check each dimension before multiplication to avoid overflow on remote chunks.
            if (columns <= 16000000 && rows <= 16000000 && columns * rows <= 16000000 && columns * rows <= (long)source.Count * 2)
            {
                originU = minU; originV = minV; width = (int)columns; height = (int)rows;
                dense = new int[width * height];
                System.Array.Fill(dense, -1);
                for (int i = 0; i < source.Count; i++)
                {
                    TerrainCell cell = source[i];
                    int index = (cell.coord.y - originV) * width + cell.coord.x - originU;
                    dense[index] = i;
                }
            }
            else
            {
                sparse = new Dictionary<Vector2Int, int>(source.Count);
                for (int i = 0; i < source.Count; i++) sparse[source[i].coord] = i;
            }
        }

        internal bool ContainsKey(Vector2Int coord) => TryGetValue(coord, out _);
        internal bool TryGetValue(Vector2Int coord, out TerrainCell cell)
        {
            cell = default;
            if (grid!=null)
            {
                if (!grid.Contains(coord.x,coord.y)) return false;
                cell.coord=coord;
                cell.terrain=grid.Land(coord.x,coord.y) ? TerrainKind.Grass : TerrainKind.Water;
                return true;
            }
            if (dense == null)
            {
                if (!sparse.TryGetValue(coord, out int sourceIndex)) return false;
                cell = cells[sourceIndex];
                return true;
            }
            long u = (long)coord.x - originU, v = (long)coord.y - originV;
            if (u < 0 || v < 0 || u >= width || v >= height) return false;
            int index = dense[(int)v * width + (int)u];
            if (index < 0) return false;
            cell = cells[index];
            return true;
        }
    }
}
