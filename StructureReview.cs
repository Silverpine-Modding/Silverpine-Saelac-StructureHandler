#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StructureHandler;

// The review and pairwise prompts share the same parsed records. A disk change
// after reviewing cannot silently substitute a different blueprint.
internal sealed class StructureReview
{
    internal readonly List<StructureFile> Files = new();
    internal readonly List<string> Sources = new();
    internal readonly List<string> Lines = new();
    internal readonly Dictionary<string, List<(float X, float Y)>> Missing = new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<(int First, int Second, int Count)> Conflicts = new();
    internal readonly HashSet<(int X, int Y)> Destinations = new();
    internal IReadOnlyCollection<(int X, int Y)> Cells => firstOwner.Keys;
    private readonly Dictionary<string, bool> available = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int X, int Y), int> firstOwner = new();
    private readonly Dictionary<(int X, int Y), List<int>> additionalOwners = new();
    private readonly Dictionary<(int, int), int> counts = new();
    internal int Objects, Terrain;

    internal void Add(string path, StructureFile file, Func<string, bool> exists)
    {
        void Check(string name, float x, float y)
        {
            if (!available.TryGetValue(name, out bool found)) available[name] = found = exists(name);
            if (found) return;
            if (!Missing.TryGetValue(name, out var points)) Missing[name] = points = new();
            points.Add((x, y));
        }
        int i = Files.Count;
        var cells = new HashSet<(int X, int Y)>();
        foreach (var item in file.objects)
        {
            Check(item.prefabName, item.x, item.y);
            cells.UnionWith(StructurePlacementPolicy.Cells(item));
        }
        foreach (var tile in file.supportingTerrain)
        {
            Check(tile.prefabName, tile.x, tile.y);
            cells.Add((tile.x, tile.y));
        }
        var tiles = new Dictionary<(int, int), (int Count, int Left, int Right, int Bottom, int Top)>();
        void RecordOverlap(int other)
        {
            counts.TryGetValue((other, i), out int count);
            counts[(other, i)] = count + 1;
        }
        foreach (var cell in cells)
        {
            var tile = StructurePlans.TileOf(cell.X, cell.Y);
            tiles[tile] = tiles.TryGetValue(tile, out var b)
                ? (b.Count + 1, Math.Min(b.Left, cell.X), Math.Max(b.Right, cell.X),
                    Math.Min(b.Bottom, cell.Y), Math.Max(b.Top, cell.Y))
                : (1, cell.X, cell.X, cell.Y, cell.Y);
            if (firstOwner.TryAdd(cell, i)) continue;
            RecordOverlap(firstOwner[cell]);
            if (!additionalOwners.TryGetValue(cell, out var previous)) additionalOwners[cell] = previous = new();
            foreach (int other in previous) RecordOverlap(other);
            previous.Add(i);
        }
        Objects += file.objects.Count;
        Terrain += file.supportingTerrain.Count;
        Destinations.UnionWith(tiles.Keys);
        Files.Add(file);
        Sources.Add(path);
        Lines.Add($"{Path.GetFileName(path)}: {file.objects.Count} objects, {file.supportingTerrain.Count} terrain, {cells.Count} cells");
        foreach (var group in tiles.OrderBy(g => g.Key))
            Lines.Add($"  World {group.Key}: {group.Value.Count} cells, X {group.Value.Left}…{group.Value.Right}, Y {group.Value.Bottom}…{group.Value.Top}");
    }

    internal void Finish()
    {
        foreach (var pair in counts.OrderBy(p => p.Key))
        {
            var (a, b) = pair.Key;
            Conflicts.Add((a, b, pair.Value));
            Lines.Add($"Overlap: {Path.GetFileName(Sources[a])} / {Path.GetFileName(Sources[b])}: {pair.Value} shared cells");
        }
        foreach (var entry in Missing)
        {
            Lines.Add($"Missing: {entry.Key} ({entry.Value.Count})");
            for (int i = 0; i < entry.Value.Count; i += 4)
                Lines.Add((i > 0 && i % 32 == 0 ? entry.Key + ": " : "  ") +
                    string.Join("  ", entry.Value.GetRange(i, Math.Min(4, entry.Value.Count - i))));
        }
        additionalOwners.Clear();
        counts.Clear();
    }
}
