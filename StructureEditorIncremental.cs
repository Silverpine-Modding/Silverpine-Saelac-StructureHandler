#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace StructureHandler;

internal sealed partial class StructureEditorUI
{
    // IDs are object indices or complemented terrain indices. Bulk edits and
    // removals invalidate them; an append or an in-place edit keeps them stable.
    private readonly Dictionary<object, int> recordIds = new();
    private readonly Dictionary<int, List<int>> commandIds = new();
    private readonly HashSet<int> visualChanges = new();
    private int previewCursor;
    private bool buildingPreview;
    private bool YieldPreview(double deadline) =>
        (previewCursor & 63) == 0 && Event.current?.type == EventType.Repaint &&
        !brushStroke && PreviewMilliseconds() >= deadline;

    private void ResetIncrementalPreview()
    {
        buildingPreview = false;
        previewCursor = 0;
        recordIds.Clear();
        commandIds.Clear();
        visualChanges.Clear();
    }

    private bool IsAppend(object record, out int id)
    {
        id = -1;
        if (structure == null || recordIds.ContainsKey(record) || renderOrderDirty) return false;
        if (record is SupportingTerrain)
        {
            int index = structure.supportingTerrain.Count - 1;
            id = ~index;
            return index >= 0 && ReferenceEquals(record, structure.supportingTerrain[index]);
        }
        id = structure.objects.Count - 1;
        return id >= 0 && ReferenceEquals(record, structure.objects[id]);
    }

    private bool TryAppendGeometry(object? record)
    {
        if (record == null || !IsAppend(record, out int id)) return false;
        bool first = cellIndex.Count == 0;
        void Add(Vector2Int cell)
        {
            if (!cellIndex.TryGetValue(cell, out var entries))
            {
                cellIndex[cell] = entries = new();
                if (PlanningTiles.IsTransitionCell(cell.x, cell.y)) transitionOverlapCount++;
            }
            entries.Add(Tuple.Create(id < 0, id < 0 ? ~id : id));
        }
        Vector2 point;
        if (record is SupportingTerrain t) { point = new Vector2(t.x, t.y); Add(new Vector2Int(t.x, t.y)); }
        else
        {
            var item = (StructureObject)record;
            point = new Vector2(item.x, item.y);
            foreach (var cell in CachedCells(item)) Add(cell);
        }
        cachedTopLeft = first ? point : new Vector2(Mathf.Min(cachedTopLeft.x, point.x), Mathf.Max(cachedTopLeft.y, point.y));
        roofMapDirty = true;
        return true;
    }

    private void QueueVisual(object? record)
    {
        if (record == null || structure == null || renderOrderDirty || !ReferenceEquals(renderOrderStructure, structure) ||
            (!recordIds.TryGetValue(record, out int id) && !IsAppend(record, out id)))
        { InvalidateVisuals(); return; }
        recordIds[record] = id;
        visualChanges.Add(id);
        previewVisualRevision++;
        previewSurfaceValid = visiblePreviewValid = false;
    }

    private int CompareDrawIds(int a, int b)
    {
        var left = previewDrawCommands[a];
        var right = previewDrawCommands[b];
        int order = left.key.CompareDepth(right.key);
        if (order == 0) order = left.objectIndex.CompareTo(right.objectIndex);
        if (order == 0) order = left.terrainIndex.CompareTo(right.terrainIndex);
        return order != 0 ? order : left.key.Sequence.CompareTo(right.key.Sequence);
    }

    private bool TryPatchPreview()
    {
        // If an edit changes part counts or diagnostics, fall back to rebuilding
        // both selection and draw indices before returning to the user.
        if (structure == null || visualChanges.Count > 256) return false;
        foreach (int id in visualChanges)
        {
            int start = previewDrawCommands.Count;
            if (id < 0)
            {
                if (~id >= structure.supportingTerrain.Count) return false;
                var t = structure.supportingTerrain[~id];
                if (previewProblems.ContainsKey(t.prefabName)) return false;
                AddPreviewCommands(t.prefabName, t.x, t.y, t.z, t.spriteVariantIndex, -1, terrainIndex: ~id);
                if (previewDrawCommands.Count == start || previewProblems.ContainsKey(t.prefabName)) return false;
            }
            else
            {
                if (id >= structure.objects.Count) return false;
                var item = structure.objects[id];
                if (previewProblems.ContainsKey(item.prefabName)) return false;
                if (!AddItemPreviewCommands(item, id))
                    AddPreviewCommands(item.prefabName, item.x, item.y, item.z, item.spriteVariantIndex, item.turnableIndex, objectIndex: id);
                if (previewProblems.ContainsKey(item.prefabName)) return false;
                markerIndex.Remove(id);
                objectSelectionBounds.Remove(id);
            }
            int count = previewDrawCommands.Count - start;
            if (!commandIds.TryGetValue(id, out var ids)) commandIds[id] = ids = new();
            bool replace = ids.Count > 0;
            if (replace && ids.Count != count) return false;
            for (int i = 0; i < count; i++)
            {
                var command = previewDrawCommands[start + i];
                int index = replace ? ids[i] : start + i;
                if (replace) drawIndex.Remove(index);
                else ids.Add(index);
                try { command.visual = PrepareSprite(command.part, command.sprite); }
                catch (Exception) { return false; } // Full rebuild reports the specific asset.
                previewDrawCommands[index] = command;
                var bounds = command.visual.selection.At(command.x, command.y);
                drawIndex.Add(index, bounds);
                if (id < 0) terrainWithVisuals.Add(~id);
                else objectSelectionBounds[id] = objectSelectionBounds.TryGetValue(id, out var previous)
                    ? PreviewSelectionShape.Union(previous, bounds) : bounds;
            }
            if (replace) previewDrawCommands.RemoveRange(start, count);
            if (id >= 0) IndexObjectMarker(structure.objects[id], id);
        }
        drawIndex.Order ??= Comparer<int>.Create(CompareDrawIds);
        visualChanges.Clear();
        return true;
    }
}
