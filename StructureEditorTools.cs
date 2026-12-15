#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StructureHandler;

internal sealed partial class StructureEditorUI
{
    private readonly EditorDocumentHistory history = new();
    private StructureFile? savedSnapshot;
    private float historyDeadline;
    private bool historyDirty;
    private readonly HashSet<object> historyChanges = new();
    private bool historyFullDiff;
    private bool brushStroke;
    private bool discardApproved;
    private Action? pendingDiscardAction;
    private (string Path, string Revision)? pendingOverwrite;
    private Vector2 detailsScroll;
    private int planningRevision;
    private bool geometryDirty = true;
    private Vector2 cachedTopLeft;
    private readonly Dictionary<StructureObject, HashSet<Vector2Int>> cachedCells = new();
    private readonly Dictionary<Vector2Int, List<Tuple<bool, int>>> cellIndex = new();
    private readonly Dictionary<string, (string Label, int Category)> catalogMetadata =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> filteredCatalog = new();
    private string lastCatalogSearch = "";
    private int lastCatalogTab = -1;
    private static readonly Dictionary<string, Sprite[]> sharedVariants = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string, int), List<StructurePosition>> sharedFootprints = new();

    private void EndLeftPreviewStroke()
    {
        brushStroke = false;
        lastBrushCell = null;
        lastPlanningCell = null;
        zoneStroke.End();
    }
    private void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        previewGesture.Reset();
        EndLeftPreviewStroke();
    }
    private void ResetDocumentTools()
    {
        ClearEditorTextInput();
        moveTarget.Reset();
        previewGesture.Reset();
        EndLeftPreviewStroke();
        deleteBrush = false;
        brushPrefabName = "";
        StopPlanningBrush();
        StopZoneBrush();
        lastSelectionCell = null;
        coordinateDraftOwner = null;
        coordinateDrafts.Clear();
    }
    internal static void ClearSharedMetadata()
    {
        sharedVariants.Clear();
        sharedFootprints.Clear();
        placementProfiles.Clear();
        editorPrefabMetadata.Clear();
        if (instance != null) instance.ClearRoofPreview();
    }
    private void ResetHistory()
    {
        historyChanges.Clear();
        historyFullDiff = false;
        history.Reset(structure);
        savedSnapshot = dirty ? null : history.Current;
        historyDirty = false;
        brushStroke = false;
    }
    private void FlushHistory(bool force = true)
    {
        if (!historyDirty || brushStroke || structure == null) return;
        if (!force && Time.realtimeSinceStartup < historyDeadline) return;
        history.Record(structure, historyFullDiff ? null : historyChanges);
        historyChanges.Clear();
        historyFullDiff = false;
        historyDirty = false;
    }
    private void Undo()
    {
        previewGesture.Reset();
        EndLeftPreviewStroke();
        FlushHistory();
        RestoreEditorSnapshot(history.Undo());
    }
    private void Redo()
    {
        previewGesture.Reset();
        EndLeftPreviewStroke();
        FlushHistory();
        RestoreEditorSnapshot(history.Redo());
    }
    private void RestoreEditorSnapshot(StructureFile? snapshot)
    {
        if (snapshot == null) return;
        ClearEditorTextInput();
        coordinateDraftOwner = null;
        coordinateDrafts.Clear();
        ClearItemEditor();
        structure = EditorDocumentCopy.Clone(snapshot);
        structure.planningTiles = PlanningTiles.Normalize(structure.planningTiles);
        lastPlanningCell = null;
        zoneStroke.End();
        selectedObject = selectedTerrain = -1;
        moveTarget.Reset();
        dirty = !EditorDocumentCopy.Equal(snapshot, savedSnapshot);
        if (!dirty) RetireCheckpoint();
        historyDirty = false;
        InvalidateRenderOrder();
    }
    private bool AllowDiscard(Action action)
    {
        if (!dirty || discardApproved) return true;
        pendingDiscardAction = action;
        return false;
    }
    private void DrawDiscardPrompt()
    {
        if (pendingDiscardAction == null) return;
        GUI.enabled = true;
        GUI.Box(new Rect(570, 360, 780, 180), "");
        GUILayout.BeginArea(new Rect(595, 380, 730, 140));
        GUILayout.Label("This structure has unsaved changes.");
        GUILayout.Label(status.StartsWith("Could not save:", StringComparison.Ordinal) ||
            status.StartsWith("Cannot save:", StringComparison.Ordinal) || status == "Enter a valid Save As name."
            ? status : "Save them, discard them, or return to editing.");
        GUILayout.Space(18);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Save and continue"))
        {
            if (string.IsNullOrWhiteSpace(currentPath) ? SaveAs() : Save(currentPath)) RunPendingDiscard();
        }
        if (GUILayout.Button("Discard changes")) RunPendingDiscard();
        if (GUILayout.Button("Keep editing")) pendingDiscardAction = null;
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }
    private void RunPendingDiscard()
    {
        var action = pendingDiscardAction;
        pendingDiscardAction = null;
        discardApproved = true;
        try { action?.Invoke(); }
        finally { discardApproved = false; }
    }
    private void DrawOverwritePrompt()
    {
        GUI.enabled = true;
        GUI.Box(new Rect(570, 360, 780, 180), "");
        GUILayout.BeginArea(new Rect(595, 380, 730, 140));
        var target = pendingOverwrite!.Value;
        bool missing = target.Revision == StructureJsonFile.Missing;
        bool wasOpen = string.Equals(target.Path, currentPath, StringComparison.OrdinalIgnoreCase);
        GUILayout.Label(System.IO.Path.GetFileName(target.Path) + (missing ? " was removed from disk." :
            wasOpen ? " changed on disk since opening or saving." : " already exists."));
        GUILayout.Label(missing ? "Recreate this file from the open document?" :
            "Replace the disk copy? Its previous contents will be kept in the .json.bak backup.");
        GUILayout.Space(18);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(missing ? "Recreate file" : "Overwrite"))
        {
            pendingOverwrite = null;
            if (Save(target.Path, target.Revision))
            {
                RefreshFiles();
                if (pendingDiscardAction != null) RunPendingDiscard();
            }
        }
        if (GUILayout.Button("Keep editing"))
        {
            pendingOverwrite = null;
            pendingDiscardAction = null;
        }
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }
    private void DrawVirtualList(ref Vector2 scroll, int count, float height,
        Func<int, string> label, Func<int, bool> selected, Action<int> click)
    {
        Rect viewport = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        const float rowHeight = 28f;
        Rect content = new(0, 0, Mathf.Max(1, viewport.width - 20), count * rowHeight);
        scroll = GUI.BeginScrollView(viewport, scroll, content, false, true);
        var rows = StructureAlgorithms.VisibleRows(scroll.y, height, rowHeight, count);
        for (int i = rows.First; i < rows.Last; i++)
        {
            Rect row = new(0, i * rowHeight, content.width, rowHeight - 2);
            if (GUI.Toggle(row, selected(i), label(i), GUI.skin.button) && !selected(i))
                click(i);
        }
        GUI.EndScrollView(true);
    }
    private HashSet<Vector2Int> CachedCells(StructureObject item)
    {
        if (!cachedCells.TryGetValue(item, out var cells))
            cachedCells[item] = cells = GetObjectCells(item);
        return cells;
    }
    private void EnsureEditorGeometry()
    {
        if (!geometryDirty) return;
        geometryDirty = false;
        roofMapDirty = true;
        planningViewportValid = false;
        cellIndex.Clear();
        cachedCells.Clear();
        planningIndex.Clear();
        planningColors.Clear();
        transitionOverlapCount = 0;
        cachedTopLeft = Vector2.zero;
        if (structure == null) return;
        bool first = true;
        void Point(float x, float y)
        {
            if (first) { cachedTopLeft = new Vector2(x, y); first = false; }
            else { cachedTopLeft.x = Mathf.Min(cachedTopLeft.x, x); cachedTopLeft.y = Mathf.Max(cachedTopLeft.y, y); }
        }
        void Add(Vector2Int cell, bool terrain, int index)
        {
            if (!cellIndex.TryGetValue(cell, out var entries))
                cellIndex[cell] = entries = new();
            entries.Add(Tuple.Create(terrain, index));
        }
        for (int i = 0; i < structure.objects.Count; i++)
        {
            var item = structure.objects[i];
            Point(item.x, item.y);
            foreach (var cell in CachedCells(item)) Add(cell, false, i);
        }
        for (int i = 0; i < structure.supportingTerrain.Count; i++)
        {
            var item = structure.supportingTerrain[i];
            Point(item.x, item.y);
            Add(new Vector2Int(item.x, item.y), true, i);
        }
        transitionOverlapCount = cellIndex.Keys.Count(cell => PlanningTiles.IsTransitionCell(cell.x, cell.y));
        structure.planningTiles ??= new List<PlanningTile>();
        bool planningOnly = first;
        foreach (var mark in structure.planningTiles)
        {
            var key = new Vector2Int(mark.x, mark.y);
            planningIndex[key] = mark;
            if (ColorUtility.TryParseHtmlString(mark.color, out Color color)) planningColors[key] = color;
            // Annotations do not affect import occupancy or existing references.
            // A planning-only document still shows its top-left preview marker.
            if (planningOnly) Point(mark.x, mark.y);
        }
    }
    private void RefreshCatalogFilter()
    {
        if (lastCatalogTab == quickPlaceTab && lastCatalogSearch == catalogSearch) return;
        lastCatalogTab = quickPlaceTab;
        lastCatalogSearch = catalogSearch;
        filteredCatalog.Clear();
        filteredCatalog.AddRange(placementCatalog.Where(name =>
            catalogMetadata[name].Category == quickPlaceTab &&
            (string.IsNullOrWhiteSpace(catalogSearch) ||
             name.Contains(catalogSearch, StringComparison.OrdinalIgnoreCase) ||
             catalogMetadata[name].Label.Contains(catalogSearch, StringComparison.OrdinalIgnoreCase))));
    }
}
