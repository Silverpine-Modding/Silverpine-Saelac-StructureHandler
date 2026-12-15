#nullable enable

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace StructureHandler;

internal sealed partial class StructureEditorUI :
    Silverpine.ModdingTools.ModToolBehaviour
{
    private const float DesignWidth = 1920f;
    private const float DesignHeight = 1080f;
    private static StructureEditorUI? instance;
    private readonly List<string> files = new();
    private readonly List<string> fileLabels = new();
    private static readonly string[] QuickPlaceCategories = { "Terrain", "Structural", "Furniture", "Nature", "Utility" };
    private string? measuredSignText;
    private GUISkin? measuredSignSkin;
    private float measuredSignHeight;
    private readonly HashSet<string> checkedFiles =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SpritePreview>> spritePreviews =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Sprite[]> spriteVariants =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> placementCatalog = new();
    private StructureFile? structure;
    private string currentPath = "";
    private string currentRevision = StructureJsonFile.Missing;
    private string saveAsName = "";
    private string addPrefabName = "";
    private string brushPrefabName = "";
    private string catalogSearch = "";
    private string addX = "0";
    private string addY = "0";
    private string addZ = "0";
    private readonly EditorMoveTarget moveTarget = new();
    private string nudgeStep = "0.25";
    private string terrainBrushZone = "";
    private bool addNpcInteractionRangeExtender;
    private bool deleteBrush;
    private int deleteLayer;
    private static readonly string[] DeleteLayers = { "Everything", "Furniture", "Walls / doors", "Ground", "Water overlay", "Items", "Other" };
    private bool showFootprintOverlay = true;
    private string status = "";
    private Vector2 fileScroll;
    private Vector2 objectScroll;
    private Vector2 terrainScroll;
    private Vector2 catalogScroll;
    private Vector2 signTextScroll;
    private Vector2 previewPan;
    private Vector2 previewOrigin;
    private int selectedObject = -1;
    private int selectedTerrain = -1;
    private int editorTab;
    private int quickPlaceTab;
    private Vector2Int? lastBrushCell;
    private Vector2Int? lastSelectionCell;
    private readonly EditorPreviewGesture previewGesture = new();
    private bool open;
    private bool dirty;
    private float zoom = 22f;
    private bool renderOrderDirty = true;
    private StructureFile? renderOrderStructure;
    private readonly List<PreviewDrawCommand> previewDrawCommands = new();

    private sealed class SpritePreview
    {
        public Sprite sprite = null!;
        public string prefabName = "";
        public Vector2 localOrigin;
        public Vector2 localAxisX;
        public Vector2 localAxisY;
        public Sprite[] turnableSprites = Array.Empty<Sprite>();
        public bool flipX;
        public bool flipY;
        public int sortingLayer;
        public int sortingOrder;
        public int renderQueue;
        public float localZ;
        public bool ySorted;
        public float sorterY;
        public int sorterOffset;
        public string turnableName = "";
        public bool variantTarget;
        public Color color = Color.white;
    }

    private sealed class PreviewDrawCommand
    {
        public PreparedSprite visual = null!;
        public SpritePreview part = null!;
        public Sprite sprite = null!;
        public float x, y;
        public int objectIndex = -1, terrainIndex = -1;
        public PreviewSortKey key;
    }

    internal static void Open(
        Silverpine.ModdingTools.ModToolSession session)
    {
        if (instance == null)
        {
            GameObject root = new("Structure Handler Editor IMGUI");
            instance = root.AddComponent<StructureEditorUI>();
        }
        else
        {
            instance.gameObject.SetActive(true);
        }

        instance.open = true;
        instance.AttachSession(session);
        instance.BuildPlacementCatalog();
        instance.RefreshFiles();
        instance.FindRecovery();
    }

    private void Close()
    {
        if (!AllowDiscard(Close)) return;
        RetireCheckpoint();
        open = false;
        // These are references to the game's existing prefab sprites, not
        // instantiated objects. Drop every editor-held reference on close.
        spritePreviews.Clear();
        spriteVariants.Clear();
        ClearRenderCaches();
        ClearItemEditor();
        conflictStructure = null;
        cachedCells.Clear();
        cellIndex.Clear();
        planningIndex.Clear();
        planningColors.Clear();
        ClearZoneColors();
        ResetDocumentTools();
        ClearSharedMetadata();
        structure = null;
        currentPath = "";
        currentRevision = StructureJsonFile.Missing;
        dirty = false;
        historyDirty = false;
        history.Reset(null);
        historyChanges.Clear();
        historyFullDiff = false;
        savedSnapshot = null;
        pendingOverwrite = null;
        InvalidateRenderOrder();
        selectedObject = -1;
        selectedTerrain = -1;
        ignorePlacementRules = false;
        gameObject.SetActive(false);
        ReleaseSession();
    }

    protected override void OnFrameworkSessionClosed()
    {
        // An emergency Mod Tools close must not discard an unsaved document.
        // Keep it in memory for the next editor open, without retaining sprites.
        open = false;
        EndLeftPreviewStroke();
        FlushHistory();
        Checkpoint();
        spritePreviews.Clear();
        spriteVariants.Clear();
        ClearRenderCaches();
        ResetDocumentTools();
        ClearItemEditor();
        ClearZoneColors();
        ClearSharedMetadata();
        ignorePlacementRules = false;
        gameObject.SetActive(false);
    }

    private void OnGUI()
    {
        if (!open)
            return;
        editorFieldSequence = 0;
        // A release outside the preview (or a new press after a missed release)
        // must end the old stroke even when another control consumes the event.
        if (Event.current.rawType == EventType.MouseDown || Event.current.rawType == EventType.MouseUp)
        {
            previewGesture.Set(Event.current.button, false);
            if (Event.current.button == 0) EndLeftPreviewStroke();
        }
        if (Event.current.type == EventType.MouseDown) FlushHistory();
        if (pendingDiscardAction == null && pendingOverwrite == null &&
            Event.current.type == EventType.KeyDown && Event.current.control && Event.current.keyCode == KeyCode.Z)
        {
            if (Event.current.shift) Redo(); else Undo();
            Event.current.Use();
        }

        GUI.enabled = true;
        GUI.color = Color.white;
        GUI.backgroundColor = Color.white;
        GUI.depth = -1000;
        using Silverpine.ModdingTools.ModGuiScope guiScope =
            Silverpine.ModdingTools.ModGui.BeginScaled(
                DesignWidth, DesignHeight);
        BeginEditorTextInput();

        Color oldBackdropColor = GUI.color;
        GUI.color = new Color(0.025f, 0.035f, 0.045f, 0.97f);
        GUI.DrawTexture(
            new Rect(0, 0, DesignWidth, DesignHeight),
            Texture2D.whiteTexture);
        GUI.color = oldBackdropColor;
        GUI.Box(new Rect(0, 0, DesignWidth, DesignHeight), "");
        if (pendingOverwrite != null) { DrawOverwritePrompt(); return; }
        if (pendingDiscardAction != null) { DrawDiscardPrompt(); return; }
        GUILayout.BeginArea(new Rect(
            12, 10, DesignWidth - 24, DesignHeight - 20));
        GUILayout.BeginHorizontal();
        GUILayout.Label("Structure Editor", GUILayout.Width(180));
        GUILayout.Label(
            structure == null
                ? "Choose a format-3 JSON file."
                : $"{Path.GetFileName(currentPath)}{(dirty ? "  (unsaved)" : "")}");
        GUI.enabled = history.CanUndo || historyDirty;
        if (GUILayout.Button("Undo", GUILayout.Width(70))) Undo();
        GUI.enabled = history.CanRedo;
        if (GUILayout.Button("Redo", GUILayout.Width(70))) Redo();
        GUI.enabled = true;
        if (GUILayout.Button("Close", GUILayout.Width(90)))
            Close();
        GUILayout.EndHorizontal();
        if (!open) { GUILayout.EndArea(); return; }

        GUILayout.BeginHorizontal();
        DrawFilePanel();
        DrawPreviewPanel();
        DrawDetailsPanel();
        GUILayout.EndHorizontal();

        if (!string.IsNullOrWhiteSpace(status))
            GUILayout.Label(status);
        GUILayout.EndArea();
        FlushHistory(force: false);
    }

    private void DrawFilePanel()
    {
        GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(230));
        GUILayout.Label("Structure files");
        if (availableDraft != null && GUILayout.Button("Recover unsaved copy"))
            Load(availableDraft);
        if (GUILayout.Button("New Blank Structure"))
            CreateBlankStructure();
        if (GUILayout.Button("Refresh"))
            RefreshFiles();
        GUI.enabled = checkedFiles.Count > 0;
        if (GUILayout.Button(
                $"Combine Checked ({checkedFiles.Count})"))
            CombineCheckedFiles();
        GUI.enabled = true;
        Rect viewport = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        const float rowHeight = 28f;
        Rect content = new(0, 0, Mathf.Max(1f, viewport.width - 20), files.Count * rowHeight);
        fileScroll = GUI.BeginScrollView(viewport, fileScroll, content, false, true);
        var rows = StructureAlgorithms.VisibleRows(fileScroll.y, viewport.height, rowHeight, files.Count);
        for (int i = rows.First; i < rows.Last; i++)
        {
            string path = files[i];
            bool wasChecked = checkedFiles.Contains(path);
            bool isChecked = GUI.Toggle(new Rect(0, i * rowHeight, 22, rowHeight - 2), wasChecked, "");
            if (isChecked != wasChecked)
            {
                if (isChecked)
                    checkedFiles.Add(path);
                else
                    checkedFiles.Remove(path);
            }
            if (GUI.Button(new Rect(24, i * rowHeight, Mathf.Max(1f, content.width - 24), rowHeight - 2), fileLabels[i]))
                Load(path);
        }
        GUI.EndScrollView(true);
        GUILayout.Space(8);
        GUILayout.Label("Save As name");
        saveAsName = EditorTextField(saveAsName, "StructureHandler.saveAs");
        GUI.enabled = structure != null &&
                      !string.IsNullOrWhiteSpace(currentPath);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Save"))
            Save(currentPath);
        GUI.enabled = structure != null;
        if (GUILayout.Button("Save As"))
            SaveAs();
        GUILayout.EndHorizontal();
        GUI.enabled = true;
        GUILayout.EndVertical();
    }

    private void DrawPreviewPanel()
    {
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.BeginHorizontal();
        GUILayout.Label("2D preview");
        if (GUILayout.Button("-", GUILayout.Width(28)))
            zoom = Mathf.Max(8f, zoom - 2f);
        GUILayout.Label($"{zoom:0}px", GUILayout.Width(48));
        if (GUILayout.Button("+", GUILayout.Width(28)))
            zoom = Mathf.Min(60f, zoom + 2f);
        if (GUILayout.Button("Center", GUILayout.Width(65)))
        {
            previewPan = Vector2.zero;
            previewOrigin = CalculateStructureCenter();
        }
        bool nextDeleteBrush = GUILayout.Toggle(
            deleteBrush, "Quick Delete", GUI.skin.button,
            GUILayout.Width(95));
        if (nextDeleteBrush != deleteBrush)
        {
            deleteBrush = nextDeleteBrush;
            lastBrushCell = null;
            if (deleteBrush)
            {
                itemBrush = false;
                StopPlanningBrush();
                StopZoneBrush();
                brushPrefabName = "";
                status =
                    "Quick Delete enabled: left-click and drag to erase; " +
                    "right-click to cancel.";
            }
        }
        showFootprintOverlay = GUILayout.Toggle(
            showFootprintOverlay, "Green Tiles", GUI.skin.button,
            GUILayout.Width(90));
        showRoofOverlay = GUILayout.Toggle(showRoofOverlay, "Roof Overlay", GUI.skin.button, GUILayout.Width(105));
        GUILayout.EndHorizontal();

        if (deleteBrush)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Erase:", GUILayout.Width(48));
            deleteLayer = GUILayout.Toolbar(deleteLayer, DeleteLayers);
            GUILayout.EndHorizontal();
        }
        DrawPlacementRulesToggle();
        DrawPreviewDiagnostics();
        Rect preview = GUILayoutUtility.GetRect(
            300, 10000, 300, 10000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        GUI.Box(preview, "");
        if (structure != null)
        {
            Vector2 center = preview.center + previewPan;
            // Keep oversized furniture and multi-part sprites inside the
            // preview instead of allowing IMGUI textures to cover controls.
            GUI.BeginGroup(preview);
            Rect clippedPreview =
                new(0f, 0f, preview.width, preview.height);
            Vector2 clippedCenter =
                center - new Vector2(preview.x, preview.y);
            if (Event.current.type == EventType.Repaint)
            {
                EnsureEditorGeometry();
                DrawCachedPreview(clippedPreview, clippedCenter);
            }
            GUI.EndGroup();
            if (!buildingPreview) HandlePreviewInput(preview, center);
        }
        DrawRoofLegend(preview);
        GUILayout.Label(
            zoneBrush
                ? "Zone brush: left-click/drag to rename terrain/floors; right-click to cancel. Middle-drag pans."
                : planningBrush
                ? $"Planning {(planningEraser ? "eraser" : planningColor)}: left-drag to mark; right-click to cancel."
                : string.IsNullOrWhiteSpace(brushPrefabName)
                ? "Drag or middle-drag to pan. Mouse wheel zooms; click to select."
                : $"Brush: {CatalogDisplayName(brushPrefabName)} — left-click/drag to place, right-click to cancel.");
        if (structure != null)
        {
            EnsureEditorGeometry();
            GUILayout.Label("Blue outline/fill: normal world-transition cells. " +
                (transitionOverlapCount > 0 ? $"Warning: {transitionOverlapCount} overlapped by this structure." : "No structure overlap."));
            string? conflict = PlacementConflict();
            if (conflict != null) GUILayout.Label("Placement conflict: " + conflict);
        }
        GUILayout.EndVertical();
    }

    private void DrawGrid(Rect rect, Vector2 center)
    {
        Vector2 origin = GetStructureCenter();
        Vector2 worldZero = new(
            center.x - origin.x * zoom,
            center.y + origin.y * zoom);
        float firstX = Mathf.Repeat(
            worldZero.x + zoom * 0.5f - rect.x, zoom);
        float firstY = Mathf.Repeat(
            worldZero.y + zoom * 0.5f - rect.y, zoom);

        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.12f);
        for (float x = firstX; x < rect.width; x += zoom)
            DrawPreviewTexture(
                new Rect(rect.x + x, rect.y, 1f, rect.height),
                Texture2D.whiteTexture);
        for (float y = firstY; y < rect.height; y += zoom)
            DrawPreviewTexture(
                new Rect(rect.x, rect.y + y, rect.width, 1f),
                Texture2D.whiteTexture);
        GUI.color = old;
    }

    private void DrawWorldTileOutlines(Rect rect, Vector2 center)
    {
        Vector2 origin = GetStructureCenter();
        float worldLeft =
            origin.x + (rect.xMin - center.x) / zoom;
        float worldRight =
            origin.x + (rect.xMax - center.x) / zoom;
        float worldTop =
            origin.y - (rect.yMin - center.y) / zoom;
        float worldBottom =
            origin.y - (rect.yMax - center.y) / zoom;

        int firstTileX = Mathf.FloorToInt((worldLeft + 50.5f) / 100f);
        int lastTileX = Mathf.CeilToInt((worldRight + 50.5f) / 100f);
        int firstTileY = Mathf.FloorToInt((worldBottom + 50.5f) / 100f);
        int lastTileY = Mathf.CeilToInt((worldTop + 50.5f) / 100f);

        Color old = GUI.color;
        GUI.color = new Color(1f, 0.55f, 0.08f, 0.95f);
        for (int tileX = firstTileX; tileX <= lastTileX; tileX++)
        {
            float boundaryX = tileX * 100f - 50.5f;
            float screenX = WorldToPreview(
                center, boundaryX, origin.y).x;
            if (screenX >= rect.xMin && screenX <= rect.xMax)
            {
                DrawPreviewTexture(
                    new Rect(screenX - 2f, rect.yMin, 5f, rect.height),
                    Texture2D.whiteTexture);
            }
        }

        for (int tileY = firstTileY; tileY <= lastTileY; tileY++)
        {
            float boundaryY = tileY * 100f - 50.5f;
            float screenY = WorldToPreview(
                center, origin.x, boundaryY).y;
            if (screenY >= rect.yMin && screenY <= rect.yMax)
            {
                DrawPreviewTexture(
                    new Rect(rect.xMin, screenY - 2f, rect.width, 5f),
                    Texture2D.whiteTexture);
            }
        }
        GUI.color = old;
    }

    private void DrawRecords(Rect preview, Vector2 center)
    {
        EnsureRenderOrder();
        EnsureVisiblePreview(preview, center);
        foreach (int index in visibleDraws)
        {
            var command = previewDrawCommands[index];
            try
            {
                DrawPrefabSprite(preview, WorldToPreview(center, command.x, command.y), command.visual);
            }
            catch (Exception exception) when (!capturingPreview)
            {
                // GL failures must reach the surface fallback. In direct mode,
                // isolate an unreadable texture instead of breaking the GUI.
                ReportPreviewProblem(command.part.prefabName, "Texture drawing failed: " + exception.Message, retry: true);
            }
        }
        DrawZoneColors(preview, center);
        DrawMissingPreviewMarkers(preview, center);
        // Editor markers are overlays, not part of the game's sprite ordering.
        if (selectedTerrain >= 0 && selectedTerrain < structure!.supportingTerrain.Count)
        {
            var terrain = structure.supportingTerrain[selectedTerrain];
            DrawTile(preview, center, terrain.x, terrain.y, new Color(1f, 0.75f, 0.1f, 0.55f));
        }
        foreach (int i in visibleMarkers)
        {
            StructureObject item = structure!.objects[i];
            if (i == selectedObject && objectSelectionBounds.TryGetValue(i, out var selectionBounds))
            {
                DrawObjectSelection(preview, center, selectionBounds);
                continue;
            }
            bool hasVisual = objectSelectionBounds.ContainsKey(i);
            if (!showFootprintOverlay && i != selectedObject && hasVisual) continue;
            DrawObject(preview, center, item, hasVisual,
                i == selectedObject
                    ? new Color(1f, 0.75f, 0.1f, 0.95f)
                    : new Color(
                        0.25f, 0.9f, 0.35f,
                        showFootprintOverlay ? 0.8f : 0f));
        }

    }

    private void DrawTopLeftMarker(Vector2 center)
    {
        Vector2 topLeft = GetTopLeftCoordinate();
        Vector2 marker = WorldToPreview(center, topLeft.x, topLeft.y);
        Color old = GUI.color;
        GUI.color = Color.red;
        DrawPreviewTexture(
            new Rect(marker.x - 5f, marker.y - 5f, 10f, 10f),
            Texture2D.whiteTexture);
        GUI.color = old;
    }

    private void EnsureRenderOrder()
    {
        if (!renderOrderDirty && ReferenceEquals(renderOrderStructure, structure) &&
            (visualChanges.Count == 0 || TryPatchPreview()))
            return;

        previewSurfaceValid = false;
        if (!buildingPreview)
        {
            ResetIncrementalPreview();
            previewDrawCommands.Clear();
            previewProblems.Clear();
            renderOrderDirty = true;
            buildingPreview = true;
        }
        double deadline = PreviewMilliseconds() + 6;
        int tiles = structure!.supportingTerrain.Count;
        while (previewCursor < tiles)
        {
            int i = previewCursor++;
            var terrain = structure.supportingTerrain[i];
            AddPreviewCommands(terrain.prefabName, terrain.x, terrain.y, terrain.z,
                terrain.spriteVariantIndex, -1, terrainIndex: i);
            if (YieldPreview(deadline)) return;
        }
        while (previewCursor < tiles + structure.objects.Count)
        {
            int i = previewCursor++ - tiles;
            var item = structure.objects[i];
            if (!AddItemPreviewCommands(item, i))
                AddPreviewCommands(item.prefabName, item.x, item.y, item.z,
                    item.spriteVariantIndex, item.turnableIndex, objectIndex: i);
            if (YieldPreview(deadline)) return;
        }
        previewDrawCommands.Sort((left, right) => left.key.CompareTo(right.key));
        RebuildPreviewIndex();
        renderOrderStructure = structure;
        renderOrderDirty = false;
        buildingPreview = false;
    }

    private void AddPreviewCommands(string prefabName, float x, float y, float z,
        int variant, int rotation, int objectIndex = -1, int terrainIndex = -1)
    {
        try
        {
            Sprite[] variants = variant < 0 ? Array.Empty<Sprite>() : GetSpriteVariants(prefabName);
            foreach (var part in GetSpritePreviews(prefabName))
            {
                Sprite sprite = part.sprite;
                int normalizedRotation = rotation;
                if (rotation >= 0 && part.turnableSprites.Length > 0)
                {
                    normalizedRotation = (rotation % part.turnableSprites.Length + part.turnableSprites.Length) % part.turnableSprites.Length;
                    sprite = part.turnableSprites[normalizedRotation];
                }
                else if (rotation < 0 && variant >= 0 && variants.Length > 0 && part.variantTarget)
                {
                    sprite = variants[(variant % variants.Length + variants.Length) % variants.Length];
                }
                if (sprite == null || PreviewLightingPolicy.IsFakeAO(sprite.name))
                {
                    ReportPreviewProblem(prefabName, "The selected sprite is missing or is a lighting overlay; showing the base sprite.");
                    sprite = part.sprite;
                }
                try { PrepareSprite(part, sprite); }
                catch (Exception exception)
                {
                    ReportPreviewProblem(prefabName, "Could not read selected sprite: " + exception.Message + " Showing the base sprite.");
                    sprite = part.sprite;
                    PrepareSprite(part, sprite);
                }
                int order = part.ySorted
                    ? PreviewSortKey.YOrder(y + part.sorterY, part.sorterOffset,
                        PreviewSortKey.RotationOffset(part.turnableName, normalizedRotation))
                    : part.sortingOrder;
                previewDrawCommands.Add(new PreviewDrawCommand
                {
                    part = part, sprite = sprite, x = x, y = y,
                    objectIndex = objectIndex, terrainIndex = terrainIndex,
                    key = new PreviewSortKey(part.sortingLayer, order, part.renderQueue,
                        z + part.localZ, previewDrawCommands.Count)
                });
            }
        }
        catch (Exception exception)
        {
            ReportPreviewProblem(prefabName, "Could not build preview: " + exception.Message, retry: true);
        }
    }

    private void DrawObject(
        Rect preview, Vector2 center, StructureObject item, bool hasVisual, Color markerColor)
    {
        // A full one-world-unit square matches prefab_tile_rock and makes the
        // serialized coordinate footprint unambiguous.
        float markerAlpha = !hasVisual
            ? Mathf.Max(markerColor.a, 0.35f)
            : markerColor.a > 0f ? 0.28f : 0f;
        if (markerAlpha <= 0f)
            return;
        Color old = GUI.color;
        GUI.color = new Color(
            markerColor.r, markerColor.g, markerColor.b,
            markerAlpha);
        foreach (Vector2Int occupied in CachedCells(item))
        {
            Vector2 occupiedPoint =
                WorldToPreview(center, occupied.x, occupied.y);
            Rect marker = new(
                occupiedPoint.x - zoom * 0.5f,
                occupiedPoint.y - zoom * 0.5f,
                zoom,
                zoom);
            if (preview.Overlaps(marker))
                DrawPreviewTexture(marker, Texture2D.whiteTexture);
        }
        GUI.color = old;
    }

    private void DrawPrefabSprite(
        Rect preview,
        Vector2 point,
        PreparedSprite visual)
    {
        Vector2 spriteCenter = point + new Vector2(
            visual.offset.x * zoom, -visual.offset.y * zoom);

        // Rotate the actual quad, not just its bounding rectangle. Preserve
        // prefab pivots, scale and mirrored child transforms.
        float width = visual.drawSize.x * zoom;
        float height = visual.drawSize.y * zoom;
        Rect drawRect = new(spriteCenter.x - width * 0.5f,
            spriteCenter.y - height * 0.5f, width, height);
        if (capturingPreview)
        {
            DrawPreviewQuad(drawRect, visual.texture, visual.uv, visual.color, visual.angle);
            return;
        }
        Color old = GUI.color;
        // Most tiles are axis-aligned: don't cross the Unity GUI matrix API
        // twice per sprite just to restore an unchanged matrix.
        if (Mathf.Abs(visual.angle) <= 0.001f)
        {
            GUI.color = visual.color;
            GUI.DrawTextureWithTexCoords(drawRect, visual.texture, visual.uv, alphaBlend: true);
            GUI.color = old;
            return;
        }
        Matrix4x4 oldMatrix = GUI.matrix;
        try
        {
            GUI.color = visual.color;
            GUIUtility.RotateAroundPivot(visual.angle, spriteCenter);
            GUI.DrawTextureWithTexCoords(drawRect, visual.texture, visual.uv, alphaBlend: true);
        }
        finally { GUI.matrix = oldMatrix; GUI.color = old; }
    }

    private List<SpritePreview> GetSpritePreviews(string prefabName)
    {
        if (spritePreviews.TryGetValue(
                prefabName, out List<SpritePreview> cached))
        {
            if (previewAssetErrors.TryGetValue(prefabName, out string reason))
                ReportPreviewProblem(prefabName, reason, retry: true);
            return cached;
        }

        List<SpritePreview> previews = new();
        spritePreviews[prefabName] = previews;
        try
        {
            GameObject? prefab = Plugin.ResolvePrefab(prefabName);
            if (prefab == null)
            {
                ReportPreviewProblem(prefabName, "Prefab is not registered. Check the supplying mod/version and its startup errors; automatic retry is enabled.", retry: true);
                return previews;
            }

            Turnable turnable =
                prefab.GetComponentInChildren<Turnable>(true);
            YSorter[] sorters = prefab.GetComponentsInChildren<YSorter>(true);
            List<SpriteRenderer> renderers = GetPreviewRenderers(prefab);
            SpriteRenderer? variantTarget = renderers.FirstOrDefault();
            if (renderers.Count == 0)
                ReportPreviewProblem(prefabName, "Prefab is registered, but has no enabled, active-branch surface sprite (it may contain only disabled renderers or lighting effects).", retry: true);

            foreach (SpriteRenderer renderer in renderers)
            {
                try
                {
                    // Imports retain the prefab root's rotation and scale.
                    Vector3 relativeOrigin = renderer.transform.position - prefab.transform.position;
                    Vector3 relativeX = renderer.transform.TransformVector(Vector3.right);
                    Vector3 relativeY = renderer.transform.TransformVector(Vector3.up);
                    bool usesTurnableSprites =
                        turnable != null &&
                        turnable.sprites != null &&
                        turnable.gameObject.GetSpriteRendererExtended() == renderer;
                    YSorter sorter = sorters.FirstOrDefault(candidate =>
                        candidate.gameObject.GetSpriteRendererExtended() == renderer);
                    var part = new SpritePreview
                    {
                        prefabName = prefabName,
                        sprite = renderer.sprite,
                        localOrigin = new Vector2(
                            relativeOrigin.x, relativeOrigin.y),
                        localAxisX = new Vector2(relativeX.x, relativeX.y),
                        localAxisY = new Vector2(relativeY.x, relativeY.y),
                        turnableSprites = usesTurnableSprites
                            ? turnable!.sprites!
                            : Array.Empty<Sprite>(),
                        flipX = renderer.flipX,
                        flipY = renderer.flipY,
                        sortingLayer = SortingLayer.GetLayerValueFromID(renderer.sortingLayerID),
                        sortingOrder = renderer.sortingOrder,
                        renderQueue = renderer.sharedMaterial != null ? renderer.sharedMaterial.renderQueue : 3000,
                        localZ = relativeOrigin.z,
                        ySorted = sorter != null,
                        sorterY = sorter != null ? sorter.transform.position.y - prefab.transform.position.y : 0f,
                        sorterOffset = sorter != null ? sorter.offset : 0,
                        turnableName = usesTurnableSprites ? turnable!.name : "",
                        variantTarget = renderer == variantTarget,
                        color = renderer.color
                    };
                    PrepareSprite(part, part.sprite);
                    previews.Add(part);
                }
                catch (Exception exception)
                {
                    ReportPreviewProblem(prefabName, "Could not read a sprite part: " + exception.Message, retry: true);
                }
            }
            previews.Sort((left, right) =>
            {
                int layer = left.sortingLayer.CompareTo(right.sortingLayer);
                return layer != 0
                    ? layer
                    : left.sortingOrder.CompareTo(right.sortingOrder);
            });
            return previews;
        }
        catch (Exception exception)
        {
            ReportPreviewProblem(prefabName, "Could not inspect prefab sprites: " + exception.Message, retry: true);
            return previews;
        }
    }

    private void MarkHistoryDirty()
    {
        dirty = true;
        historyDirty = true;
        historyDeadline = Event.current != null && Event.current.rawType == EventType.KeyDown
            ? Time.realtimeSinceStartup + 0.35f : 0f;
    }

    private void MarkStructureDirty(bool geometryChanged = true, bool renderChanged = false,
        bool zonesChanged = true, object? changedRecord = null, bool sameTerrainCell = false)
    {
        MarkHistoryDirty();
        if (changedRecord == null) historyFullDiff = true;
        else historyChanges.Add(changedRecord);
        if (zonesChanged) zoneRevision++;
        if (geometryChanged)
        {
            if (changedRecord is StructureObject changedObject) cachedCells.Remove(changedObject);
            else if (changedRecord == null) cachedCells.Clear();
            if (sameTerrainCell) roofMapDirty = true;
            else if (!geometryDirty && !TryAppendGeometry(changedRecord)) geometryDirty = true;
            // A single placement has already passed CheckPlacement (including
            // slot checks). Imported documents and bulk edits still need a scan.
            if (changedRecord != null && conflictRevision == placementRevision &&
                ReferenceEquals(conflictStructure, structure) && cachedPlacementConflict == null)
                conflictRevision++;
            placementRevision++;
            if (changedRecord == null) placementIndexDirty = true;
            else if (!placementIndexDirty) IndexPlacementRecord(changedRecord);
        }
        if (geometryChanged || renderChanged) QueueVisual(changedRecord);
    }

    private void InvalidateRenderOrder()
    {
        InvalidateVisuals();
        placementIndexDirty = true;
        placementRevision++;
        zoneRevision++;
        geometryDirty = true;
        cachedCells.Clear();
    }

    private void InvalidateVisuals()
    {
        ResetIncrementalPreview();
        previewVisualRevision++;
        previewSurfaceValid = false;
        renderOrderDirty = true;
        renderOrderStructure = null;
        visiblePreviewValid = false;
    }

    private static bool IsPreviewLightingEffect(
        SpriteRenderer renderer, Transform prefabRoot)
    {
        if (PreviewLightingPolicy.IsLightingEffect(
                renderer.gameObject.name, renderer.sprite?.name,
                renderer.sharedMaterial?.name,
                renderer.sharedMaterial?.shader?.name))
            return true;

        // Some prefabs put an otherwise generically named renderer underneath
        // a FakeAO container. Inspect that branch only, never the world scene.
        for (Transform current = renderer.transform; current != null;
             current = current.parent)
        {
            if (PreviewLightingPolicy.IsFakeAO(current.name)) return true;
            if (current == prefabRoot) break;
        }
        return false;
    }

    internal Sprite[] GetSpriteVariants(string prefabName)
    {
        if (spriteVariants.TryGetValue(prefabName, out Sprite[] cached))
            return cached;

        Sprite[] variants = GetSpriteVariantsForPrefab(prefabName);
        // Cache no-variant results too: thousands of plain floor tiles must not
        // repeat reflection. Failed preview retries invalidate this entry, and
        // Refresh Previews clears both the instance and shared caches.
        spriteVariants[prefabName] = variants;
        return variants;
    }

    internal static Sprite[] GetSpriteVariantsForPrefab(string prefabName)
    {
        if (sharedVariants.TryGetValue(prefabName, out var cached)) return cached;
        List<Sprite> result = new();
        bool inspected = false, hasSpriteFields = false;
        try
        {
            GameObject? prefab =
                Plugin.ResolvePrefab(prefabName);
            if (prefab != null)
            {
                foreach (MonoBehaviour component in
                         prefab.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null || component is Turnable)
                        continue;
                    foreach (FieldInfo field in component.GetType().GetFields(
                                 BindingFlags.Instance |
                                 BindingFlags.Public |
                                 BindingFlags.NonPublic))
                    {
                        if (!typeof(IEnumerable<Sprite>).IsAssignableFrom(field.FieldType)) continue;
                        hasSpriteFields = true;
                        if (field.GetValue(component) is IEnumerable<Sprite> sprites)
                            result.AddRange(sprites.Where(sprite => sprite != null));
                    }
                }
                inspected = true;
            }
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning(
                $"Could not inspect sprite variants for {prefabName}: " +
                exception.Message);
        }

        var variants = result.Distinct().ToArray();
        // A resolved prefab without variant fields is a stable negative for
        // this scene. Empty sprite lists can still be populated by another mod.
        if (inspected && (variants.Length > 0 || !hasSpriteFields)) sharedVariants[prefabName] = variants;
        return variants;
    }

    private void DrawTile(
        Rect preview, Vector2 center, float worldX, float worldY, Color color)
    {
        Vector2 point = WorldToPreview(center, worldX, worldY);
        Rect tile = new(
            point.x - zoom * 0.42f, point.y - zoom * 0.42f,
            zoom * 0.84f, zoom * 0.84f);
        if (!preview.Overlaps(tile))
            return;
        Color old = GUI.color;
        GUI.color = color;
        DrawPreviewTexture(tile, Texture2D.whiteTexture);
        GUI.color = old;
    }

    private static bool IsPreviewInputPass(EventType type) =>
        type is not (EventType.Layout or EventType.Repaint or EventType.Used);

    private void HandlePreviewInput(Rect preview, Vector2 center)
    {
        Event current = Event.current;
        // Layout provides a dummy preview rect, often between every drag
        // event. Never treat it as the pointer leaving a brush stroke.
        if (!IsPreviewInputPass(current.type)) return;
        // A text field/scrollbar owns a drag even if the pointer leaves its
        // rectangle and crosses the preview. Never turn that into paint/pan.
        if (GUIUtility.hotControl != 0 || pendingDiscardAction != null || !preview.Contains(current.mousePosition))
        {
            lastBrushCell = null;
            lastPlanningCell = null;
            zoneStroke.BreakPath();
            return;
        }
        if (current.type == EventType.MouseDown) previewGesture.Set(current.button, true);
        if (current.type == EventType.MouseDrag && !previewGesture.Owns(current.button)) return;
        if (current.type == EventType.ScrollWheel)
        {
            lastPlanningCell = lastBrushCell = null;
            zoneStroke.BreakPath();
            float next = Mathf.Clamp(zoom * Mathf.Pow(1.12f, -current.delta.y), 8f, 60f);
            Vector2 pointer = current.mousePosition - preview.center;
            previewPan = pointer - (pointer - previewPan) * (next / zoom);
            zoom = next;
            current.Use();
            return;
        }

        if (current.type == EventType.MouseDrag && current.button == 2)
        {
            lastBrushCell = null;
            lastPlanningCell = null;
            zoneStroke.BreakPath();
            previewPan += current.delta;
            current.Use();
            return;
        }

        if (HandleItemInput(center)) return;
        if (HandleZoneInput(center)) return;
        if (HandlePlanningInput(center)) return;

        if (deleteBrush)
        {
            if (current.type == EventType.MouseDown && current.button == 1)
            {
                deleteBrush = false;
                lastBrushCell = null;
                status = "Quick Delete cancelled.";
                current.Use();
                return;
            }
            if ((current.type == EventType.MouseDown ||
                 current.type == EventType.MouseDrag) &&
                current.button == 0)
            {
                Vector2Int cell =
                    PreviewToWorldCell(center, current.mousePosition);
                if (!lastBrushCell.HasValue || lastBrushCell.Value != cell)
                {
                    brushStroke = true;
                    DeleteAtCell(cell);
                    lastBrushCell = cell;
                }
                current.Use();
            }
            else if (current.type == EventType.MouseUp &&
                     current.button == 0)
            {
                lastBrushCell = null;
                current.Use();
            }
            return;
        }

        if (current.type == EventType.MouseDown && current.button == 1 &&
            !string.IsNullOrWhiteSpace(brushPrefabName))
        {
            status = "Quick-place brush cancelled.";
            brushPrefabName = "";
            lastBrushCell = null;
            current.Use();
            return;
        }

        if (!string.IsNullOrWhiteSpace(brushPrefabName))
        {
            if ((current.type == EventType.MouseDown ||
                 current.type == EventType.MouseDrag) &&
                current.button == 0)
            {
                Vector2Int cell = PreviewToWorldCell(center, current.mousePosition);
                if (!lastBrushCell.HasValue || lastBrushCell.Value != cell)
                {
                    brushStroke = true;
                    foreach (var point in BrushPath(cell))
                        PlaceBrushObject(point, point == cell ? PreviewToWorldPoint(center, current.mousePosition) : null);
                    lastBrushCell = cell;
                }
                current.Use();
            }
            else if (current.type == EventType.MouseUp && current.button == 0)
            {
                lastBrushCell = null;
                current.Use();
            }
            return;
        }

        if (current.type == EventType.MouseDrag && current.button == 0)
        {
            previewPan += current.delta;
            current.Use();
        }
        else if (current.type == EventType.MouseDown && current.button == 0)
        {
            Vector2Int clickedCell =
                PreviewToWorldCell(center, current.mousePosition);
            List<Tuple<bool, int>> candidates = FindPreviewSelections(
                PreviewToWorldPoint(center, current.mousePosition), clickedCell);

            if (candidates.Count == 0)
            {
                selectedObject = -1;
                selectedTerrain = -1;
            }
            else
            {
                int currentIndex = candidates.FindIndex(candidate =>
                    candidate.Item1
                        ? selectedTerrain == candidate.Item2
                        : selectedObject == candidate.Item2);
                int nextIndex =
                    lastSelectionCell == clickedCell && currentIndex >= 0
                        ? (currentIndex + 1) % candidates.Count
                        : 0;
                Tuple<bool, int> next = candidates[nextIndex];
                selectedObject = next.Item1 ? -1 : next.Item2;
                selectedTerrain = next.Item1 ? next.Item2 : -1;
                editorTab = next.Item1 ? 1 : StructureItemData.IsItem(structure!.objects[next.Item2]) ? 4 : 0;
            }

            lastSelectionCell = clickedCell;
            if (candidates.Count > 1)
            {
                status =
                    $"Overlapping records: click again for the next " +
                    $"({candidates.Count} total).";
            }
            current.Use();
        }
    }

    private Vector2Int PreviewToWorldCell(Vector2 center, Vector2 screenPoint)
        => Vector2Int.RoundToInt(PreviewToWorldPoint(center, screenPoint));

    private Vector2 PreviewToWorldPoint(Vector2 center, Vector2 screenPoint)
    {
        Vector2 origin = GetStructureCenter();
        return new Vector2(
            origin.x + (screenPoint.x - center.x) / zoom,
            origin.y - (screenPoint.y - center.y) / zoom);
    }

    private IEnumerable<Vector2Int> BrushPath(Vector2Int cell)
    {
        if (!lastBrushCell.HasValue) { yield return cell; yield break; }
        var from = lastBrushCell.Value;
        foreach (var point in PlanningTiles.Stroke(from.x, from.y, cell.x, cell.y).Skip(1))
            yield return new Vector2Int(point.X, point.Y);
    }

    private void PlaceBrushObject(Vector2Int cell, Vector2? freePosition = null)
    {
        if (structure == null)
            return;
        if (!TryFloat(addZ, out float z) || !StructurePlacementPolicy.Supported(z))
        { status = "Enter a valid Z within ±10,000,000 before placing."; return; }
        if (IsQuickPlaceSupportingTerrain(brushPrefabName))
        {
            CollectPlacementCandidates(new[] { cell });
            SupportingTerrain? existingTerrain =
                placementCandidates.OfType<SupportingTerrain>().FirstOrDefault(item =>
                    item.x == cell.x &&
                    item.y == cell.y &&
                    item.prefabName.Equals(
                        brushPrefabName,
                        StringComparison.OrdinalIgnoreCase));
            var terrain = existingTerrain?.PlacementDraft() ?? new SupportingTerrain
                { prefabName = brushPrefabName, x = cell.x, y = cell.y };
            terrain.z = z;
            ZonePainting.SetBrushZone(terrain, terrainBrushZone);
            PlaceEditorTerrain(terrain, true, existingTerrain);
            return;
        }

        var profile = Profile(brushPrefabName);
        float snapY = profile.Snap >= 0 ? profile.Snap / 32f : 0f;
        Vector2 position = ignorePlacementRules && freePosition.HasValue
            ? freePosition.Value : new Vector2(cell.x, cell.y + snapY);
        int rotation = GetDefaultTurnableIndex(brushPrefabName);
        if (!TryEditorFootprint(brushPrefabName, rotation, out var offsets)) return;
        if (!PlaceEditorObject(new StructureObject
        {
            prefabName = brushPrefabName,
            x = position.x,
            y = position.y,
            z = z,
            npcInteractionRangeExtender =
                addNpcInteractionRangeExtender,
            turnableIndex = rotation, occupiedOffsets = offsets
        }, true)) return;
        addX = Format(position.x);
        addY = Format(position.y);
    }

    private bool EraseLayer(object record)
    {
        if (deleteLayer == 0) return true;
        string name = record is SupportingTerrain t ? t.prefabName : ((StructureObject)record).prefabName;
        var slot = GetPlacementSlot(name);
        if (slot == PlacementSlot.Wall) return deleteLayer == 2;
        if (slot == PlacementSlot.Ground) return deleteLayer == 3;
        if (slot == PlacementSlot.WaterOverlay) return deleteLayer == 4;
        if (record is StructureObject o && StructureItemData.IsItem(o)) return deleteLayer == 5;
        return deleteLayer == (GetQuickPlaceCategory(name) == 2 ? 1 : 6);
    }

    private void DeleteAtCell(Vector2Int cell)
    {
        if (structure == null)
            return;

        // Gather the interpolated segment before compacting either list.
        // Multi-cell objects crossed more than once are still removed once.
        var cells = new HashSet<Vector2Int>(BrushPath(cell));
        CollectPlacementCandidates(cells);
        var targets = new HashSet<object>(placementCandidates.Where(record => RecordOccupies(record, cells) && EraseLayer(record)));
        int removed = RemoveIndexedRecords(targets);
        if (removed == 0)
        {
            status = $"Nothing to delete at {cell.x}, {cell.y}.";
            return;
        }

        selectedObject = -1;
        selectedTerrain = -1;
        // Index removal is already complete; do not rebuild it on every drag.
        bool wasDirty = placementIndexDirty;
        MarkStructureDirty();
        placementIndexDirty = wasDirty;
        status = $"Deleted {removed} record(s) along {cells.Count} cell(s).";
    }

    private Vector2 WorldToPreview(Vector2 center, float x, float y)
    {
        Vector2 origin = GetStructureCenter();
        return center + new Vector2((x - origin.x) * zoom, -(y - origin.y) * zoom);
    }

    private Vector2 GetStructureCenter()
    {
        return previewOrigin;
    }

    private Vector2 CalculateStructureCenter()
    {
        if (structure == null)
            return Vector2.zero;
        float left = float.PositiveInfinity, bottom = float.PositiveInfinity;
        float right = float.NegativeInfinity, top = float.NegativeInfinity;
        void Include(float x, float y)
        {
            left = Mathf.Min(left, x); right = Mathf.Max(right, x);
            bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
        }
        foreach (var item in structure.objects) Include(item.x, item.y);
        foreach (var tile in structure.supportingTerrain) Include(tile.x, tile.y);
        if (!EditorStructureMove.HasContent(structure))
        {
            if (structure.planningTiles.Count == 0) return Vector2.zero;
            foreach (var mark in structure.planningTiles) Include(mark.x, mark.y);
        }
        return new Vector2((left + right) / 2f, (bottom + top) / 2f);
    }

    private void DrawDetailsPanel()
    {
        GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(330));
        int previousTab = editorTab;
        GUILayout.BeginHorizontal();
        if (GUILayout.Toggle(
                editorTab == 0, "Objects", GUI.skin.button))
            editorTab = 0;
        if (GUILayout.Toggle(
                editorTab == 1, "Terrain", GUI.skin.button))
            editorTab = 1;
        if (GUILayout.Toggle(
                editorTab == 2, "Quick Place", GUI.skin.button))
            editorTab = 2;
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Toggle(editorTab == 4, "Items", GUI.skin.button)) editorTab = 4;
        if (GUILayout.Toggle(editorTab == 3, "Plan", GUI.skin.button)) editorTab = 3;
        GUILayout.EndHorizontal();
        if (previousTab != editorTab)
        {
            StopPlanningBrush();
            StopZoneBrush();
            itemBrush = false;
            if (editorTab == 3 || editorTab == 4)
            {
                deleteBrush = false;
                brushPrefabName = "";
            }
        }

        if (structure == null)
        {
            GUILayout.Label("No structure loaded.");
            GUILayout.EndVertical();
            return;
        }

        detailsScroll = GUILayout.BeginScrollView(detailsScroll);
        if (editorTab == 0)
            DrawObjectsTab();
        else if (editorTab == 1)
            DrawTerrainTab();
        else if (editorTab == 2)
            DrawQuickPlaceTab();
        else if (editorTab == 4)
            DrawItemsTab();
        else
            DrawPlanningTab();
        GUILayout.EndScrollView();
        GUILayout.EndVertical();
    }

    private void DrawObjectsTab()
    {
        GUILayout.Label("Objects");
        DrawVirtualList(ref objectScroll, structure!.objects.Count, 190,
            i => { var item = structure.objects[i]; return $"{i + 1}. {item.prefabName} ({item.x:0.##}, {item.y:0.##})"; },
            i => selectedObject == i,
            i => { selectedObject = i; selectedTerrain = -1; });

        if (selectedObject >= 0 && selectedObject < structure.objects.Count)
            DrawSelectedObject();

        DrawMoveEntireStructure();
    }

    private void DrawTerrainTab()
    {
        DrawZoneBrushControls();
        GUILayout.Space(8);
        GUILayout.Label("Supporting terrain");
        DrawVirtualList(ref terrainScroll, structure!.supportingTerrain.Count, 240,
            i => { var item = structure.supportingTerrain[i]; return $"{i + 1}. {item.prefabName} ({item.x}, {item.y})"; },
            i => selectedTerrain == i,
            i => { selectedTerrain = i; selectedObject = -1; });

        if (selectedTerrain >= 0 &&
            selectedTerrain < structure.supportingTerrain.Count)
            DrawSelectedTerrain();
    }

    private void DrawQuickPlaceTab()
    {
        string[] categories = QuickPlaceCategories;
        GUILayout.BeginHorizontal();
        for (int index = 0; index < 3; index++)
            if (GUILayout.Toggle(
                    quickPlaceTab == index,
                    categories[index],
                    GUI.skin.button))
                quickPlaceTab = index;
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        for (int index = 3; index < categories.Length; index++)
            if (GUILayout.Toggle(
                    quickPlaceTab == index,
                    categories[index],
                    GUI.skin.button))
                quickPlaceTab = index;
        GUILayout.EndHorizontal();

        string category = categories[
            Mathf.Clamp(quickPlaceTab, 0, categories.Length - 1)];
        GUILayout.Label($"Quick-place {category.ToLowerInvariant()}");
        if (quickPlaceTab == 0 || quickPlaceTab == 1 || zoneBrush ||
            IsQuickPlaceSupportingTerrain(brushPrefabName))
        {
            DrawZoneBrushControls();
            PlanningLabel("Quick-placed terrain also uses this zone name.");
        }
        catalogSearch = LabeledTextField("Search", catalogSearch);
        RefreshCatalogFilter();
        DrawVirtualList(ref catalogScroll, filteredCatalog.Count, 330,
            i => catalogMetadata[filteredCatalog[i]].Label, _ => false, i =>
            {
                addPrefabName = brushPrefabName = filteredCatalog[i];
                StopPlanningBrush();
                StopZoneBrush();
                addZ = GetQuickPlaceDefaultZ(brushPrefabName).ToString(CultureInfo.InvariantCulture);
                deleteBrush = false;
                lastBrushCell = null;
                status = $"Brush selected: {catalogMetadata[brushPrefabName].Label}.";
            });

        GUILayout.Space(8);
        GUILayout.Label("Add generic prefab (default state)");
        addPrefabName = LabeledTextField("Prefab", addPrefabName);
        addX = LabeledTextField("X", addX);
        addY = LabeledTextField("Y", addY);
        addZ = LabeledTextField("Z", addZ);
        addNpcInteractionRangeExtender = GUILayout.Toggle(
            addNpcInteractionRangeExtender,
            " Add NPC interaction range extender to new objects");
        if (GUILayout.Button("Add object"))
            AddObject();
    }

    private void DrawMoveEntireStructure()
    {
        GUILayout.Space(8);
        GUILayout.Label("Move entire structure");
        if (structure == null || !EditorStructureMove.HasContent(structure))
        {
            GUILayout.Label("No objects or terrain to move. Planning marks stay in place.");
            return;
        }
        GUILayout.Label("Planning marks stay at their world coordinates.");
        Vector2 movementReference = GetMovementReferenceCoordinate();
        bool hasObject = selectedObject >= 0 && selectedObject < structure.objects.Count;
        bool hasTerrain = selectedTerrain >= 0 && selectedTerrain < structure.supportingTerrain.Count;
        object anchor = hasObject ? structure.objects[selectedObject] :
            hasTerrain ? structure.supportingTerrain[selectedTerrain] : structure;
        moveTarget.Observe(anchor, movementReference.x, movementReference.y);
        string label = hasObject ? "Selected-object" : hasTerrain ? "Selected-terrain" : "Top-left";
        GUILayout.Label($"{label} reference: {Format(movementReference.x)}, " +
            Format(movementReference.y) + (hasObject || hasTerrain ? "" : "  (red dot)"));
        moveTarget.X = LabeledTextField("Target X", moveTarget.X);
        moveTarget.Y = LabeledTextField("Target Y", moveTarget.Y);
        if (GUILayout.Button(
                selectedObject >= 0 || selectedTerrain >= 0
                    ? "Move selected reference to coordinate"
                    : "Move top-left to coordinate"))
            MoveToCoordinate();
    }

    private void DrawSelectedTerrain()
    {
        SupportingTerrain item =
            structure!.supportingTerrain[selectedTerrain];
        GUILayout.Label("Selected supporting terrain");
        string prefab = PrefabTextField(item, item.prefabName);
        GUILayout.Label("Coordinates: press Enter to apply");
        string x = CoordinateTextField(item, "X", item.x.ToString(CultureInfo.InvariantCulture), true);
        string y = CoordinateTextField(item, "Y", item.y.ToString(CultureInfo.InvariantCulture), true);
        string z = CoordinateTextField(item, "Z", Format(item.z));
        string zone = LabeledTextField(
            "Zone", item.hasMapZoneName ? item.mapZoneName : "");
        if (prefab != item.prefabName && TryEditorPrefab(prefab, out var resolved, true, item.components,
            item.lockSpriteVariant ? item.spriteVariantIndex : -1, namedZone: item.hasMapZoneName && !string.IsNullOrEmpty(item.mapZoneName)))
        {
            var draft = item.PlacementDraft();
            draft.prefabName = resolved;
            PlaceEditorTerrain(draft, false, item);
        }
        if (int.TryParse(x, out int nextX) && nextX != item.x)
        {
            ChangeTerrainPlacement(item, nextX, item.y);
        }
        if (int.TryParse(y, out int nextY) && nextY != item.y)
        {
            ChangeTerrainPlacement(item, item.x, nextY);
        }
        if (z != Format(item.z)) SetFloat(item, z, value => item.z = value, item.z);
        string currentZone =
            item.hasMapZoneName ? item.mapZoneName : "";
        if (zone != currentZone)
        {
            item.mapZoneName = zone;
            item.hasMapZoneName = true;
            terrainBrushZone = zone;
            MarkStructureDirty(geometryChanged: false, changedRecord: item);
        }

        DrawSpritePicker(item, item.prefabName, ref item.spriteVariantIndex, ref item.lockSpriteVariant);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Left")) ChangeTerrainPlacement(item, item.x - 1, item.y);
        if (GUILayout.Button("Right")) ChangeTerrainPlacement(item, item.x + 1, item.y);
        if (GUILayout.Button("Up")) ChangeTerrainPlacement(item, item.x, item.y + 1);
        if (GUILayout.Button("Down")) ChangeTerrainPlacement(item, item.x, item.y - 1);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Duplicate"))
        {
            var copy = (SupportingTerrain)EditorDocumentCopy.Copy(item)!;
            copy.x++;
            PlaceEditorTerrain(copy, false);
        }
        if (GUILayout.Button("Delete"))
        {
            structure.supportingTerrain.RemoveAt(selectedTerrain);
            selectedTerrain = Mathf.Min(
                selectedTerrain,
                structure.supportingTerrain.Count - 1);
            MarkStructureDirty();
        }
        GUILayout.EndHorizontal();
    }

    private void DrawSelectedObject()
    {
        StructureObject item = structure!.objects[selectedObject];
        if (StructureItemData.IsItem(item))
        {
            DrawSelectedItem(item);
            return;
        }
        GUILayout.Label("Selected object");
        string prefab = PrefabTextField(item, item.prefabName);
        string displayedX = Format(item.x), displayedY = Format(item.y);
        GUILayout.Label("Coordinates: press Enter to apply");
        string x = CoordinateTextField(item, "X", displayedX);
        string y = CoordinateTextField(item, "Y", displayedY);
        string z = CoordinateTextField(item, "Z", Format(item.z));
        if (prefab != item.prefabName) ChangeObjectPrefab(item, prefab);
        // Display formatting is not an edit. In particular, turning native
        // rules back on must not snap a previously free-placed object.
        if (x != displayedX && TryFloat(x, out float nextX)) ChangeObjectPlacement(item, nextX, item.y);
        if (y != displayedY && TryFloat(y, out float nextY)) ChangeObjectPlacement(item, item.x, nextY);
        if (z != Format(item.z)) SetFloat(item, z, value => item.z = value, item.z);

        if (PrefabHasSign(item.prefabName) ||
            item.hasEditableSignMessage)
        {
            string currentMessage = item.hasEditableSignMessage
                ? item.signMessage
                : EditorPrefabInfo(item.prefabName).SignMessage;
            string nextMessage =
                ScrollableSignTextField(currentMessage);
            if (nextMessage != currentMessage)
            {
                item.signMessage = nextMessage;
                item.hasEditableSignMessage = true;
                MarkStructureDirty(geometryChanged: false, zonesChanged: false, changedRecord: item);
            }
        }

        if (item.prefabName.StartsWith(
                "prefab_tile_", StringComparison.OrdinalIgnoreCase) ||
            PrefabHasMapZone(item.prefabName) ||
            item.hasMapZoneName)
        {
            string currentZone =
                item.hasMapZoneName ? item.mapZoneName : "";
            string nextZone = LabeledTextField("Floor zone", currentZone);
            if (nextZone != currentZone)
            {
                item.mapZoneName = nextZone;
                item.hasMapZoneName = true;
                terrainBrushZone = nextZone;
                MarkStructureDirty(geometryChanged: false, changedRecord: item);
            }
        }

        DrawDoorAccess(item);
        DrawFurnitureCollision(item);

        bool nextRangeExtender = GUILayout.Toggle(
            item.npcInteractionRangeExtender,
            " Add NPC interaction range extender");
        if (nextRangeExtender != item.npcInteractionRangeExtender)
        {
            item.npcInteractionRangeExtender = nextRangeExtender;
            MarkStructureDirty(geometryChanged: false, zonesChanged: false, changedRecord: item);
        }

        int rotationCount = GetTurnableSpriteCount(item.prefabName);
        if (rotationCount > 1)
        {
            int rotation = item.turnableIndex < 0 ? GetDefaultTurnableIndex(item.prefabName) : item.turnableIndex;
            int next = DrawChoice("Furniture rotation", rotation, rotationCount);
            if (next != rotation) ChangeObjectPlacement(item, item.x, item.y, next);
        }
        if (item.turnableIndex < 0)
            DrawSpritePicker(item, item.prefabName, ref item.spriteVariantIndex, ref item.lockSpriteVariant);

        DrawNudgeControls(item);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Duplicate"))
        {
            var copy = (StructureObject)EditorDocumentCopy.Copy(item)!;
            copy.x++;
            PlaceEditorObject(copy, false);
        }
        if (GUILayout.Button("Delete"))
        {
            structure.objects.RemoveAt(selectedObject);
            selectedObject = Mathf.Min(selectedObject, structure.objects.Count - 1);
            MarkStructureDirty();
        }
        GUILayout.EndHorizontal();
    }

    private static int DrawChoice(string label, int index, int count)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(index < 0 ? $"{label}: Default" : $"{label}: {index % count + 1}/{count}");
        if (GUILayout.Button("Previous", GUILayout.Width(75)))
            index = StructureAlgorithms.StepChoice(index, count, false);
        if (GUILayout.Button("Next", GUILayout.Width(55)))
            index = StructureAlgorithms.StepChoice(index, count, true);
        GUILayout.EndHorizontal();
        return index;
    }

    private void DrawSpritePicker(object record, string prefabName, ref int index, ref bool locked)
    {
        int count = GetSpriteVariants(prefabName).Length;
        if (count <= 1) return;
        int next = DrawChoice("Sprite", index, count);
        if (next == index) return;
        index = next;
        locked = true;
        MarkStructureDirty(geometryChanged: false, renderChanged: true, zonesChanged: false, changedRecord: record);
    }

    private static bool PrefabHasSign(string prefabName)
        => EditorPrefabInfo(prefabName).HasSign;

    private static bool PrefabHasMapZone(string prefabName)
        => EditorPrefabInfo(prefabName).HasZone;

    private static string GetPrefabStringField(
        string prefabName, string fieldName, params Type[] componentTypes)
    {
        GameObject? prefab =
            Plugin.ResolvePrefab(prefabName);
        if (prefab == null)
            return "";
        foreach (Type type in componentTypes)
        {
            Component component = prefab.GetComponentInChildren(type, true);
            FieldInfo field = type.GetField(
                fieldName,
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic);
            if (component != null && field?.GetValue(component) is string value)
                return value;
        }

        return "";
    }

    private string LabeledTextField(string label, string value)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(65));
        value = EditorTextField(value);
        GUILayout.EndHorizontal();
        return value;
    }

    private string ScrollableSignTextField(string value)
    {
        GUILayout.Label("Sign text");
        float contentWidth = 275f;
        if (measuredSignText != value || measuredSignSkin != GUI.skin)
        {
            measuredSignText = value; measuredSignSkin = GUI.skin;
            measuredSignHeight = Mathf.Max(52f, GUI.skin.textArea.CalcHeight(new GUIContent(value ?? ""), contentWidth));
        }
        float contentHeight = measuredSignHeight;
        signTextScroll = GUILayout.BeginScrollView(
            signTextScroll,
            alwaysShowHorizontal: false,
            alwaysShowVertical: contentHeight > 68f,
            GUILayout.Height(72f));
        value = GUILayout.TextArea(
            value ?? "",
            GUILayout.Width(contentWidth),
            GUILayout.Height(contentHeight));
        GUILayout.EndScrollView();
        return value;
    }

    private void SetFloat(object record, string text, Action<float> set, float oldValue)
    {
        if (TryFloat(text, out float value) && value != oldValue)
        {
            set(value);
            // This control edits Z only: order changes, XY occupancy does not.
            MarkStructureDirty(geometryChanged: false, renderChanged: true, zonesChanged: false, changedRecord: record);
        }
    }

    private bool RefreshFiles()
    {
        try
        {
            Directory.CreateDirectory(Plugin.StructuresDirectory);
            var found = Directory.GetFiles(Plugin.StructuresDirectory, "*.json");
            Array.Sort(found, StringComparer.OrdinalIgnoreCase);
            files.Clear();
            files.AddRange(found);
            fileLabels.Clear();
            fileLabels.AddRange(files.Select(Path.GetFileNameWithoutExtension));
            checkedFiles.RemoveWhere(path => !files.Contains(path, StringComparer.OrdinalIgnoreCase));
            status = $"{files.Count} structure file(s) found.";
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            status = "Could not refresh the structure file list: " + e.Message;
            Plugin.Log.LogWarning(status);
            return false;
        }
    }

    private void BuildPlacementCatalog()
    {
        placementCatalog.Clear();
        catalogMetadata.Clear();
        lastCatalogTab = -1;
        try
        {
            foreach (string name in Plugin.GetKnownPrefabNames().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (IsUnsafeQuickPlaceName(name)) continue;
                    GameObject? prefab = Plugin.ResolvePrefab(name);
                    if (prefab == null || WorldPrefabPolicy.CannotReconstruct(prefab) != null ||
                        GetPreviewRenderers(prefab).Count == 0) continue;
                    catalogMetadata[name] = (CatalogDisplayName(name), GetQuickPlaceCategory(name));
                    placementCatalog.Add(name);
                }
                catch (Exception exception)
                {
                    if (loggedPreviewProblems.Add("catalog:" + name))
                        Plugin.Log.LogWarning($"Skipped quick-place preview '{name}': {exception.Message}");
                }
            }
            placementCatalog.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(
                catalogMetadata[left].Label, catalogMetadata[right].Label));
        }
        catch (Exception exception)
        {
            Plugin.Log.LogError(
                "Could not build the editor placement catalog: " + exception);
            status = "Could not build the quick-place catalog.";
        }
    }

    private static string CatalogDisplayName(string prefabName)
    {
        if (prefabName.Equals(RailingPrefab.Name, StringComparison.OrdinalIgnoreCase))
            return "wooden bridge railing";
        string value = prefabName.StartsWith(
                "prefab_", StringComparison.OrdinalIgnoreCase)
            ? prefabName.Substring("prefab_".Length)
            : prefabName;
        return value.Replace('_', ' ');
    }

    private static int GetDefaultTurnableIndex(string prefabName)
    {
        Turnable? turnable =
            Plugin.ResolvePrefab(prefabName)
                ?.GetComponentInChildren<Turnable>(true);
        return turnable?.sprites is { Length: > 0 } ? turnable.GetIndex() : -1;
    }

    private static int GetTurnableSpriteCount(string prefabName)
        => EditorPrefabInfo(prefabName).Rotations;

    internal static List<StructurePosition> GetPrefabOccupiedOffsets(
        string prefabName, int turnableIndex)
    {
        var key = (prefabName, turnableIndex);
        if (sharedFootprints.TryGetValue(key, out var footprint)) return footprint;
        footprint = BuildPrefabOccupiedOffsets(prefabName, turnableIndex, out bool cacheable);
        if (cacheable) sharedFootprints[key] = footprint;
        return footprint;
    }

    private bool TryEditorFootprint(string name, int rotation, out List<StructurePosition> offsets)
    {
        try { offsets = GetPrefabOccupiedOffsets(name, rotation); return true; }
        catch (InvalidDataException e) { offsets = null!; status = e.Message; return false; }
    }

    private static List<StructurePosition> BuildPrefabOccupiedOffsets(
        string prefabName, int turnableIndex, out bool cacheable)
    {
        GameObject? prefab = Plugin.ResolvePrefab(prefabName);
        cacheable = prefab != null;
        Turnable? turnable =
            prefab?.GetComponentInChildren<Turnable>(true);
        BoxCollider2D? box = prefab?.GetComponentsInChildren<BoxCollider2D>(true)
            .FirstOrDefault(c => c.enabled && PreviewRendererDiscovery.IsBranchActive(c.transform, prefab.transform));
        if (box != null)
        {
            // Imports preserve prefab rotation/scale; the native Turnable only
            // swaps the sprite and shadows, not this collider's transform.
            Vector2 center = box.transform.TransformPoint(box.offset) - prefab!.transform.position;
            Vector2 u = box.transform.TransformVector(new Vector3(box.size.x, 0, 0));
            Vector2 v = box.transform.TransformVector(new Vector3(0, box.size.y, 0));
            var cells = PrefabFootprint.Box(prefabName, center.x, center.y, u.x, u.y, v.x, v.y);
            if (cells.Count > 0) return cells;
        }
        if (turnable == null || turnable.sprites == null ||
            turnable.sprites.Length == 0)
            return new List<StructurePosition>
                { new() { x = 0, y = 0 } };

        if (turnableIndex < 0) turnableIndex = turnable.GetIndex();
        int index = (turnableIndex % turnable.sprites.Length +
                     turnable.sprites.Length) % turnable.sprites.Length;
        Sprite sprite = turnable.sprites[index];
        if (sprite == null)
        {
            cacheable = false;
            return new List<StructurePosition> { new() };
        }
        Bounds bounds = sprite.bounds;
        return PrefabFootprint.Sprite(prefabName, bounds.min.x, bounds.min.y, bounds.max.x, bounds.max.y);
    }

    internal static HashSet<Vector2Int> GetObjectCells(StructureObject item)
        => StructurePlacementPolicy.Cells(item).Select(c => new Vector2Int(c.X, c.Y)).ToHashSet();

    private static bool IsQuickPlaceSupportingTerrain(string prefabName)
    {
        return StructurePlacementPolicy.IsTerrainRecordName(prefabName);
    }

    private static int GetQuickPlaceCategory(string prefabName)
    {
        GameObject? prefab = Plugin.ResolvePrefab(prefabName);
        if (IsStructuralQuickPlace(prefabName, prefab))
            return 1;

        if (prefabName.ContainsAnyIgnoreCase(
                "tree", "grass", "bush", "plant", "crop", "flower",
                "herb", "mushroom", "rock", "boulder", "ore", "stump",
                "log", "reed", "vine", "cactus", "sapling"))
            return 3;

        if (prefab != null &&
            (prefab.GetComponent<Tree>() != null ||
             prefab.GetComponent<ResourceNode>() != null))
            return 3;

        if (IsQuickPlaceSupportingTerrain(prefabName))
            return 0;

        if (prefabName.ContainsAnyIgnoreCase(
                "furniture", "chair", "table", "bench", "bed", "bath",
                "sofa", "couch", "shelf", "cabinet", "counter", "stool",
                "desk", "wardrobe", "dresser", "rug", "carpet", "towel",
                "candle", "lantern", "lamp", "decoration", "decor"))
            return 2;

        return 4;
    }

    private static bool IsStructuralQuickPlace(
        string prefabName, GameObject? prefab)
    {
        if (prefabName.StartsWith(
                "prefab_wall_", StringComparison.OrdinalIgnoreCase) ||
            prefabName.ContainsAnyIgnoreCase(
                "door", "window", "railing", "fence", "gate", "roof",
                "stair", "bridge", "foundation", "pillar", "column"))
            return true;

        if (prefabName.StartsWith(
                "prefab_tile_", StringComparison.OrdinalIgnoreCase) &&
            prefabName.ContainsAnyIgnoreCase(
                "floor", "wood", "plank", "stone", "brick", "cobble",
                "concrete", "metal", "marble", "slate", "carpet"))
            return true;

        return prefab != null &&
               (prefab.GetComponentInChildren<Door>(true) != null ||
                prefab.GetComponentInChildren<Window>(true) != null);
    }

    private static float GetQuickPlaceDefaultZ(string prefabName)
    {
        GameObject? prefab =
            Plugin.ResolvePrefab(prefabName);
        bool isWallDoorOrWindow =
            prefabName.StartsWith(
                "prefab_wall_", StringComparison.OrdinalIgnoreCase) ||
            prefabName.ContainsAnyIgnoreCase("door", "window") ||
            (prefab != null &&
             (prefab.GetComponentInChildren<Door>(true) != null ||
              prefab.GetComponentInChildren<Window>(true) != null));
        return isWallDoorOrWindow ? 0.5f : 1f;
    }

    private static bool IsUnsafeQuickPlaceName(string prefabName)
    {
        return string.IsNullOrWhiteSpace(prefabName) ||
               prefabName.Equals("prefab_item", StringComparison.OrdinalIgnoreCase) ||
               prefabName.ContainsAnyIgnoreCase(
                   "player", "npc_", "enemy", "monster",
                   "projectile", "particle", "effect_", "vfx", "sfx",
                   "audio", "music", "camera", "cursor", "selector",
                   "marker", "spawner", "spawnpoint", "trigger",
                   "cutscene", "dialog", "quest", "ui_", "canvas");
    }

    private void Load(string path)
    {
        if (!AllowDiscard(() => Load(path))) return;
        try
        {
            bool recovering = path.EndsWith(".draft", StringComparison.OrdinalIgnoreCase);
            int normalizedRecords = 0;
            string revision = StructureJsonFile.Missing;
            StructureFile loaded = recovering ? EditorRecovery.Read(path) :
                ReadEditableFile(path, out normalizedRecords, out revision);
            RetireCheckpoint();
            if (recovering) recovery = new EditorRecovery(path);
            FindRecovery();
            ClearItemEditor();
            ResetDocumentTools();
            structure = loaded;
            InvalidateRenderOrder();
            currentPath = recovering ? "" : path;
            currentRevision = revision;
            saveAsName = recovering ? loaded.name + " recovered" : Path.GetFileNameWithoutExtension(path);
            selectedObject = -1;
            selectedTerrain = -1;
            previewPan = Vector2.zero;
            previewOrigin = CalculateStructureCenter();
            dirty = recovering || normalizedRecords > 0;
            status = $"Loaded {loaded.objects.Count} objects and " +
                     $"{loaded.supportingTerrain.Count} terrain records." +
                     (normalizedRecords > 0
                         ? $" Normalized {normalizedRecords} tile, footprint or component list(s). Save to keep the corrections."
                         : "");
            if (recovering) status = "Recovered as an unsaved copy. Use Save As to keep it.";
            ResetHistory();
        }
        catch (Exception exception)
        {
            status = "Could not load file: " + exception.Message;
            Plugin.Log.LogError(exception);
        }
    }

    private void CombineCheckedFiles()
    {
        if (!AllowDiscard(CombineCheckedFiles)) return;

        try
        {
            List<StructureFile> sources = checkedFiles
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => ReadEditableFile(path, out _, out _))
                .ToList();

            var objects = EditorRecordMerge.Objects(sources);
            var terrain = EditorRecordMerge.Terrain(sources);

            var combined = new StructureFile
            {
                formatVersion = 3,
                name = "Combined Structure",
                gameVersion = Application.version,
                exportedUtc = DateTime.UtcNow.ToString("O"),
                objects = objects,
                supportingTerrain = terrain,
                planningTiles = PlanningTiles.Normalize(sources.SelectMany(source => source.planningTiles)),
                occupiedPositions = new List<StructurePosition>(),
                serializedObjectsBase64 = ""
            };
            // Only discard the current item's draft once all sources have been read and merged.
            RetireCheckpoint();
            ClearItemEditor();
            structure = combined;
            ResetDocumentTools();
            InvalidateRenderOrder();
            currentPath = "";
            currentRevision = StructureJsonFile.Missing;
            saveAsName = "Combined Structure";
            selectedObject = -1;
            selectedTerrain = -1;
            previewPan = Vector2.zero;
            previewOrigin = CalculateStructureCenter();
            MarkStructureDirty();
            ResetHistory();
            status =
                $"Combined {sources.Count} JSON files into " +
                $"{objects.Count} objects and {terrain.Count} terrain records. " +
                (PlacementConflict() is string conflict ? "Both versions were kept. " + conflict :
                    "Choose Save As to create the shared JSON.");
        }
        catch (Exception exception)
        {
            status = "Could not combine files: " + exception.Message;
            Plugin.Log.LogError(exception);
        }
    }

    private static StructureFile ReadEditableFile(
        string path, out int normalizedRecords, out string revision)
    {
        object? deserialized = StringSerializationAPI.Deserialize(
            typeof(StructureFile), StructureJsonFile.Read(path, out revision));
        if (deserialized is not StructureFile file)
            throw new InvalidDataException(
                $"Could not read {Path.GetFileName(path)} as a structure file.");
        if (file.formatVersion != 3)
            throw new InvalidDataException(
                "Only readable format-3 files can be edited safely.");
        file.objects ??= new List<StructureObject>();
        file.supportingTerrain ??= new List<SupportingTerrain>();
        // Derived from the actual footprint on save; not part of an edit.
        file.occupiedPositions = new List<StructurePosition>();
        file.planningTiles = PlanningTiles.Normalize(file.planningTiles);
        normalizedRecords = StructurePlacementPolicy.ValidateDocumentGeometry(file, repairMissingAnchor: true);
        normalizedRecords += StructureFileNormalizer.MoveTileObjectsToTerrain(file);
        return file;
    }


    private void CreateBlankStructure()
    {
        if (!AllowDiscard(CreateBlankStructure)) return;

        string baseName = "New Structure";
        string path = Path.Combine(
            Plugin.StructuresDirectory, baseName + ".json");
        int suffix = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(
                Plugin.StructuresDirectory,
                $"{baseName} {suffix++}.json");
        }

        var blank = new StructureFile
        {
            formatVersion = 3,
            name = Path.GetFileNameWithoutExtension(path),
            gameVersion = Application.version,
            exportedUtc = DateTime.UtcNow.ToString("O"),
            occupiedPositions = new List<StructurePosition>(),
            supportingTerrain = new List<SupportingTerrain>(),
            objects = new List<StructureObject>(),
            serializedObjectsBase64 = ""
        };
        string revision;
        try
        {
            revision = StructureJsonFile.Write(path, StringSerializationAPI.Serialize(typeof(StructureFile), blank),
                allowOverwrite: false, expectedRevision: StructureJsonFile.Missing);
        }
        catch (Exception error)
        {
            status = "Could not create blank structure: " + error.Message;
            Plugin.Log.LogError(error);
            return;
        }
        ClearItemEditor();
        RetireCheckpoint();
        structure = blank;
        ResetDocumentTools();
        InvalidateRenderOrder();
        currentPath = path;
        currentRevision = revision;
        saveAsName = structure.name;
        selectedObject = -1;
        selectedTerrain = -1;
        previewPan = Vector2.zero;
        previewOrigin = Vector2.zero;
        dirty = false;
        ResetHistory();
        if (RefreshFiles()) status =
            $"Created blank structure {Path.GetFileName(path)}. " +
            "Use Quick Place to begin building.";
    }

    private void AddObject()
    {
        if (structure == null || string.IsNullOrWhiteSpace(addPrefabName) ||
            !TryFloat(addX, out float x) ||
            !TryFloat(addY, out float y) ||
            !TryFloat(addZ, out float z) || !StructurePlacementPolicy.Supported(x) ||
            !StructurePlacementPolicy.Supported(y) || !StructurePlacementPolicy.Supported(z))
        {
            status = "Enter a prefab name and valid X, Y, and Z numbers.";
            return;
        }

        if (!TryEditorPrefab(addPrefabName, out var resolved)) return;
        if (IsQuickPlaceSupportingTerrain(resolved))
        {
            if (!StructureAlgorithms.IsGridTranslation(x, y))
            {
                status = "Terrain requires whole-number X and Y coordinates.";
                return;
            }
            string previousBrush = brushPrefabName;
            brushPrefabName = resolved;
            try { PlaceBrushObject(new Vector2Int(Mathf.RoundToInt(x), Mathf.RoundToInt(y))); }
            finally { brushPrefabName = previousBrush; }
            return;
        }

        int rotation = GetDefaultTurnableIndex(resolved);
        if (!TryEditorFootprint(resolved, rotation, out var offsets)) return;
        PlaceEditorObject(new StructureObject
        {
            prefabName = resolved,
            x = x,
            y = y,
            z = z,
            npcInteractionRangeExtender =
                addNpcInteractionRangeExtender,
            turnableIndex = rotation, occupiedOffsets = offsets
        }, true);
    }

    private void MoveToCoordinate()
    {
        if (structure == null ||
            !TryFloat(moveTarget.X, out float targetX) ||
            !TryFloat(moveTarget.Y, out float targetY))
        {
            status = "Enter valid destination coordinates.";
            return;
        }

        Vector2 reference = GetMovementReferenceCoordinate();
        string? problem = EditorStructureMove.MoveTo(structure, reference.x, reference.y, targetX, targetY, GetPlacementSlot);
        if (problem != null) { status = problem; return; }
        MarkStructureDirty();
        Vector2 moved = GetMovementReferenceCoordinate();
        status = $"Moved the structure reference to {Format(moved.x)}, {Format(moved.y)}.";
    }

    private bool SaveAs()
    {
        if (structure == null || string.IsNullOrWhiteSpace(saveAsName) ||
            saveAsName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            status = "Enter a valid Save As name.";
            return false;
        }
        string path = Path.Combine(Plugin.StructuresDirectory, saveAsName.Trim() + ".json");
        bool saved = Save(path);
        if (saved) RefreshFiles();
        return saved;
    }

    private bool Save(string path, string? confirmedRevision = null)
    {
        if (structure == null || string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            StructurePlacementPolicy.ValidateDocumentGeometry(structure);
            foreach (var item in structure.objects)
                if (StructurePlans.OwnerConflictAt(item, item.x, item.y) is string ownerConflict)
                { status = "Cannot save: " + ownerConflict; return false; }
            string? conflict = StructurePlacementPolicy.FindConflict(structure, GetPlacementSlot);
            if (conflict != null) { status = "Cannot save: " + conflict; return false; }
            var occupied = StructurePlacementPolicy.SavedPositions(structure);
            var document = structure.WithSaveHeader(Path.GetFileNameWithoutExtension(path), occupied);
            string expected = confirmedRevision ?? (string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)
                ? currentRevision : StructureJsonFile.Missing);
            var revision = StructureJsonFile.Write(path, StringSerializationAPI.Serialize(typeof(StructureFile), document),
                expectedRevision: expected);
            // The filename and derived footprint belong to the file we just wrote.
            // Applying them to the editing model would create a phantom undo step
            // and discard any redo branch just because the player clicked Save As.
            currentPath = path;
            currentRevision = revision;
            dirty = false;
            history.Record(structure);
            historyFullDiff = false;
            historyChanges.Clear();
            savedSnapshot = history.Current;
            RetireCheckpoint();
            historyDirty = false;
            status = "Saved " + Path.GetFileName(path) + ".";
            return true;
        }
        catch (StructureFileChangedException changed)
        {
            pendingOverwrite = (path, changed.Revision);
            return false;
        }
        catch (Exception exception)
        {
            status = "Could not save: " + exception.Message;
            Plugin.Log.LogError(exception);
            return false;
        }
    }

    private static string Format(float value) => StructureAlgorithms.FormatCoordinate(value);

    private Vector2 GetTopLeftCoordinate()
    {
        EnsureEditorGeometry();
        return cachedTopLeft;
    }

    private Vector2 GetMovementReferenceCoordinate()
    {
        if (structure != null &&
            selectedObject >= 0 &&
            selectedObject < structure.objects.Count)
        {
            StructureObject selected = structure.objects[selectedObject];
            return new Vector2(selected.x, selected.y);
        }
        if (structure != null &&
            selectedTerrain >= 0 &&
            selectedTerrain < structure.supportingTerrain.Count)
        {
            SupportingTerrain selected =
                structure.supportingTerrain[selectedTerrain];
            return new Vector2(selected.x, selected.y);
        }

        return GetTopLeftCoordinate();
    }

    private static bool TryFloat(string value, out float result) =>
        float.TryParse(
            value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
        StructureAlgorithms.IsFinite(result);
}
