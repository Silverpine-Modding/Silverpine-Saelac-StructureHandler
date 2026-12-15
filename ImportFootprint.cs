#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StructureHandler;

// Exact cells replaced by successful imports in this save, not world-tile
// protection and not a prohibition against active objects at those cells.
internal sealed class ImportFootprint
{
    private readonly Dictionary<(int, int), HashSet<(int X, int Y)>> tiles = new();

    internal bool Contains(int x, int y) =>
        tiles.TryGetValue(StructurePlans.TileOf(x, y), out var cells) && cells.Contains((x, y));
    internal bool HasHistory => tiles.Count != 0;
    internal void Record(IEnumerable<(int X, int Y)> imported)
    {
        foreach (var cell in imported)
        {
            var tile = StructurePlans.TileOf(cell.X, cell.Y);
            if (!tiles.TryGetValue(tile, out var cells)) tiles[tile] = cells = new();
            cells.Add(cell);
        }
    }
    internal void Reset() => tiles.Clear();
    internal List<StructurePosition> Capture() => tiles.Values.SelectMany(cells => cells).OrderBy(p => p.X).ThenBy(p => p.Y)
        .Select(p => new StructurePosition { x = p.X, y = p.Y }).ToList();

    internal static HashSet<(int X, int Y)> Read(IEnumerable<StructurePosition>? records)
    {
        var result = new HashSet<(int X, int Y)>();
        foreach (var item in records ?? Array.Empty<StructurePosition>())
        {
            if (item == null || item.x < -10000000 || item.x > 10000000 ||
                item.y < -10000000 || item.y > 10000000)
                throw new InvalidDataException("Invalid imported-cell record.");
            result.Add((item.x, item.y));
        }
        return result;
    }

    internal void Restore(HashSet<(int X, int Y)> validated)
    {
        Reset();
        Record(validated);
    }

    internal void ClearWorldTile(int x, int y) => tiles.Remove((x, y));
}
