#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace StructureHandler;

internal static class ZonePainting
{
    internal static void SetBrushZone(SupportingTerrain tile, string zone)
    {
        // Import restores native components first. A blank repaint has to
        // explicitly clear any old MapZone name stored in that payload.
        tile.mapZoneName = string.IsNullOrWhiteSpace(zone) ? "" : zone;
        tile.hasMapZoneName = tile.mapZoneName.Length != 0 || tile.hasMapZoneName ||
            tile.components?.Any(c => c != null && SavedComponentBinding.IsNative(c.type, "MapZone")) == true;
    }

    // Entries come from the editor's cell index. Change metadata only: never
    // replace prefabs, decode/overwrite component state, or create empty tiles.
    internal static int Apply(StructureFile file, IEnumerable<Tuple<bool, int>> entries, string zone,
        HashSet<object>? changes = null)
    {
        int changed = 0;
        foreach (var entry in entries)
        {
            if (entry.Item1)
            {
                var tile = file.supportingTerrain[entry.Item2];
                if (tile.hasMapZoneName && tile.mapZoneName == zone) continue;
                tile.hasMapZoneName = true;
                tile.mapZoneName = zone;
                changes?.Add(tile);
            }
            else
            {
                var tile = file.objects[entry.Item2];
                // Legacy tile records are accepted, but walls/furniture must
                // not gain a zone merely because they overlap painted ground.
                if (!StructurePlacementPolicy.IsTerrainRecordName(tile.prefabName) ||
                    (tile.hasMapZoneName && tile.mapZoneName == zone)) continue;
                tile.hasMapZoneName = true;
                tile.mapZoneName = zone;
                changes?.Add(tile);
            }
            changed++;
        }
        return changed;
    }
}

internal sealed class ZonePaintStroke
{
    private bool dragging;
    private (int X, int Y)? previous;

    internal IEnumerable<(int X, int Y)> Trace(int x, int y, bool begin)
    {
        if (begin) { dragging = true; previous = null; }
        if (!dragging) return Array.Empty<(int, int)>();
        var from = previous ?? (x, y);
        previous = (x, y);
        return PlanningTiles.Stroke(from.Item1, from.Item2, x, y);
    }

    // Leaving the preview, zooming, or panning must not paint a connecting line.
    internal void BreakPath() => previous = null;
    internal void End() { dragging = false; previous = null; }
}
