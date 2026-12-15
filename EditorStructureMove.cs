#nullable enable
using System;
using System.Linq;

namespace StructureHandler;

internal sealed class EditorMoveTarget
{
    private object? source;
    private float lastX, lastY;
    internal string X = "", Y = "";

    internal void Reset() => source = null;

    // Keep pending input through repaints, but never reuse it after a nudge,
    // record replacement or change to the unselected top-left reference.
    internal void Observe(object anchor, float x, float y)
    {
        if (ReferenceEquals(source, anchor) && x == lastX && y == lastY) return;
        source = anchor;
        lastX = x;
        lastY = y;
        X = StructureAlgorithms.FormatCoordinate(x);
        Y = StructureAlgorithms.FormatCoordinate(y);
    }
}

internal static class EditorStructureMove
{
    internal static bool HasContent(StructureFile file) =>
        file.objects.Count > 0 || file.supportingTerrain.Count > 0;

    // The plan is a world-space reference layer. Neither its positions nor its
    // presence participate in the bounds, alignment, or commit of a move.
    internal static string? MoveTo(StructureFile file, float referenceX, float referenceY,
        float targetX, float targetY, Func<string, PlacementSlot> slot)
    {
        if (!HasContent(file)) return "No objects or terrain to move.";
        if (!StructurePlacementPolicy.Supported(targetX) || !StructurePlacementPolicy.Supported(targetY) ||
            !StructurePlacementPolicy.Supported(referenceX) || !StructurePlacementPolicy.Supported(referenceY))
            return "The destination is outside the supported coordinate range.";
        // Two legal coordinates can be farther apart than a float can count
        // in whole tiles. Round an accepted grid delta once for every layer.
        double x = (double)targetX - referenceX, y = (double)targetY - referenceY;
        if (file.supportingTerrain.Count > 0 || file.objects.Any(item => slot(item.prefabName) != PlacementSlot.None))
        {
            if (!StructureAlgorithms.IsGridTranslation(x, y))
                return FormattableString.Invariant($"Ground, walls and water overlays move by whole tiles. Nearest aligned target: {(float)(referenceX + Math.Round(x)):R}, {(float)(referenceY + Math.Round(y)):R}.");
            x = Math.Round(x);
            y = Math.Round(y);
        }
        if (x == 0 && y == 0) return "The structure is already at that destination.";
        float X(StructureObject item) => (float)(item.x + x);
        float Y(StructureObject item) => (float)(item.y + y);
        if (file.objects.Any(item => !StructurePlacementPolicy.FitsAt(item, X(item), Y(item))) ||
            file.supportingTerrain.Any(item => !StructurePlacementPolicy.Supported(item.x + x) ||
                                                !StructurePlacementPolicy.Supported(item.y + y)))
            return "The destination is outside the supported coordinate range.";

        // Validate before changing any records, including half-cell anchors
        // whose rounded footprint can change even on an integer translation.
        foreach (var item in file.objects)
            if (StructurePlans.OwnerConflictAt(item, X(item), Y(item)) is string reason)
                return "Cannot move: " + reason;
        int dx = (int)Math.Round(x), dy = (int)Math.Round(y);
        var translated = new StructureFile {
            objects = file.objects.Where(i => slot(i.prefabName) != PlacementSlot.None)
                .Select(i => new StructureObject { prefabName = i.prefabName,
                    x = X(i), y = Y(i), occupiedOffsets = i.occupiedOffsets }).ToList(),
            supportingTerrain = file.supportingTerrain.Select(t => new SupportingTerrain {
                prefabName = t.prefabName, x = t.x + dx, y = t.y + dy }).ToList()
        };
        if (StructurePlacementPolicy.FindConflict(translated, slot) is string conflict) return "Cannot move: " + conflict;
        foreach (var item in file.objects) { item.x = X(item); item.y = Y(item); }
        foreach (var tile in file.supportingTerrain) { tile.x += dx; tile.y += dy; }
        return null;
    }
}
