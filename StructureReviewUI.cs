#nullable enable
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Silverpine.ModdingTools;
using UnityEngine;
using UnityEngine.UI;

namespace StructureHandler;

internal sealed partial class StructureControlsUI
{
    private int page;
    private bool Current(int epoch) => open && epoch == StructureSaveState.SaveEpoch && !SerializationManager.loadingSave;
    private Button ReviewPage(InventoryUI inventory, string title)
    {
        ClearPanel();
        var layout = GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 24, 24);
        layout.spacing = 8;
        var template = ModUi.GetInventoryButtonTemplate(inventory);
        ImportText(template, transform, title, 44, 28);
        return template;
    }

    private IEnumerator ReviewFiles(InventoryUI inventory, string[] paths)
    {
        int epoch = StructureSaveState.SaveEpoch;
        var template = ReviewPage(inventory, "Review import");
        int ticket = page;
        var progress = ImportText(template, transform, "", 88, 21, true);
        ImportButton(template, transform, "Cancel", () => ShowImportSelection(inventory), 48);
        var review = new StructureReview();
        string? problem = null;
        for (int i = 0; i < paths.Length; i++)
        {
            progress.text = $"Checking {i + 1} / {paths.Length}: {Path.GetFileName(paths[i])}";
            yield return null;
            if (ticket != page || !Current(epoch)) yield break;
            try
            {
                var file = StructureTransfer.ReadFile(paths[i]);
                review.Add(paths[i], file, name => Plugin.ResolvePrefab(name) != null);
            }
            catch (Exception e)
            {
                problem = "Fix the listed files or uncheck them before importing.";
                review.Lines.Add(Path.GetFileName(paths[i]) + ": " + e.Message);
            }
        }
        progress.text = "Checking placement, dependencies and queued sections…";
        yield return null;
        if (ticket != page || !Current(epoch)) yield break;
        review.Finish();
        if (review.Missing.Count > 0) problem = "Missing prefabs. Install their mods or edit the listed records.";
        if (problem == null)
        {
            try { StructureTransfer.ValidateReview(review); }
            catch (Exception e) { problem = e.Message; }
        }
        template = ReviewPage(inventory, "Review import");
        ImportText(template, transform, $"{review.Objects} objects • {review.Terrain} terrain • {review.Cells.Count} unique cells\n" +
            $"{review.Destinations.Count} world tiles • {review.Conflicts.Count} overlaps • {review.Missing.Count} missing prefabs", 64, 20, true);
        var content = CreateImportScrollList();
        if (problem != null) review.Lines.Insert(0, problem);
        ShowReport(template, content, review);
        ImportText(template, transform, problem == null
            ? "Import replaces occupied cells. Distant sections queue until you visit. You choose the winner for each overlap."
            : "Import blocked. Nothing was changed. See details above.", 64, 19, true);
        var footer = ImportButtonRow("Review actions", 48);
        ImportButton(template, footer, "Back", () => ShowImportSelection(inventory), 48);
        ImportButton(template, footer, "Confirm Import", () =>
        {
            if (Current(epoch)) CloseAndRun(() => StructureTransfer.ImportReviewed(review, epoch));
        }, 48).interactable = problem == null;
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
    }

    private static void ReviewLine(Button template, Transform content, string line)
    {
        var label = ImportText(template, content, line, 36, 18, true);
        SetImportHeight(label.gameObject, Mathf.Max(36, label.GetPreferredValues(line, 515, 10000).y + 10));
    }

    private static void ShowReport(Button template, RectTransform content, StructureReview report, int start = 0)
    {
        // A missing terrain mod can affect thousands of cells. Keep every
        // coordinate available without creating thousands of live TMP labels.
        const int rows = 48;
        foreach (Transform child in content.Cast<Transform>().ToArray())
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        int end = Math.Min(report.Lines.Count, start + rows);
        if (start > 0) ImportButton(template, content, "Previous results",
            () => ShowReport(template, content, report, start - rows), 40);
        for (int i = start; i < end; i++) ReviewLine(template, content, report.Lines[i]);
        if (end < report.Lines.Count) ImportButton(template, content, $"Next results ({end} / {report.Lines.Count})",
            () => ShowReport(template, content, report, end), 40);
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        var scroll = content.GetComponentInParent<ScrollRect>();
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = 1;
    }

    private void ShowQueue(InventoryUI inventory)
    {
        var template = ReviewPage(inventory, "Queued structures");
        int epoch = StructureSaveState.SaveEpoch;
        var queue = StructureSaveState.Pending;
        var content = CreateImportScrollList();
        if (queue.Count == 0) ReviewLine(template, content, "No pending sections.");
        foreach (var entry in queue)
        {
            ImportButton(template, content, $"({entry.x}, {entry.y})  {entry.structure.name}", () =>
            {
                if (Current(epoch) && queue.Contains(entry)) ShowEntry(inventory, entry, epoch, false);
                else Close();
            }, 44);
        }
        ImportText(template, transform, "Select a section to inspect, retry or cancel it. Sections for the same tile run in order.", 68, 19, true);
        ImportButton(template, transform, "Back", () => Rebuild(inventory), 48);
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
    }

    private void ShowEntry(InventoryUI inventory, PendingTileImport entry, int epoch, bool confirm)
    {
        var queue = StructureSaveState.Pending;
        bool CanChange() => Current(epoch) && queue.Contains(entry) && StructureSaveState.EditBlockReason == null &&
            !StructureSaveState.Mutating && !StructureSaveState.Unloading;
        bool CanRetry() => CanChange() && StructureSaveState.TryCurrentTile(out var current) &&
            current.x == entry.x && current.y == entry.y &&
            queue.FirstOrDefault(p => p.x == entry.x && p.y == entry.y) == entry;
        var template = ReviewPage(inventory, $"World tile ({entry.x}, {entry.y})");
        var content = CreateImportScrollList();
        var review = new StructureReview();
        try
        {
            foreach (var file in new[] { entry.structure }.Concat(entry.boundaryTail ?? Enumerable.Empty<StructureFile>()))
                review.Add(file.name, file, name => Plugin.ResolvePrefab(name) != null);
            review.Finish();
            if (review.Missing.Count == 0)
                StructureTransfer.ValidateImportFiles(review.Files, enforcePlacement: true);
        }
        catch (Exception e) { review.Lines.Insert(0, e.Message); }
        ShowReport(template, content, review);
        ImportText(template, transform, StructureSaveState.EditBlockReason ?? (confirm
            ? "Cancel this queued section, including any grouped fragments? Placed objects, JSON files and tile protection stay unchanged."
            : "Retry processes this tile in order, starting with its first section. Visit the tile first. Save normally to keep queue changes."), 92, 19, true);
        var footer = ImportButtonRow("Queue actions", 48);
        ImportButton(template, footer, "Back", () => ShowQueue(inventory), 48);
        if (!confirm)
            ImportButton(template, footer, "Retry tile", () =>
            {
                if (!CanRetry()) { ShowQueue(inventory); return; }
                CloseAndRun(() =>
                {
                    PauseMenuManager.Instance.Close();
                    StructureSaveState.RetryQueue();
                });
            }, 48).interactable = CanRetry();
        ImportButton(template, footer, confirm ? "Confirm cancellation" : "Cancel section", () =>
        {
            if (!CanChange()) { Close(); return; }
            if (!confirm) { ShowEntry(inventory, entry, epoch, true); return; }
            queue.Remove(entry);
            ShowQueue(inventory);
        }, 48).interactable = CanChange();
    }
}
