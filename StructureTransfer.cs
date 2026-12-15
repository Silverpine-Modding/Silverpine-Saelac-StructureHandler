#nullable enable

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Silverpine.ModdingTools;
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

internal static class StructureTransfer
{
    private static HashSet<string>? BaseShedObjects;
    private static readonly FieldInfo PendingPoolStarts = AccessTools.Field(typeof(ObjectPool), "toCallStartOn");
    private static Vector2Int? ExportTopLeft;
    private static Vector2Int? ExportBottomRight;
    internal static void ResetExportBounds() => ExportTopLeft = ExportBottomRight = null;
    private static bool CurrentSession(int epoch) =>
        epoch == StructureSaveState.SaveEpoch && !SerializationManager.loadingSave;
    private static bool HasCompleteExportBounds =>
        ExportTopLeft.HasValue && ExportBottomRight.HasValue;

    internal static string TopLeftButtonLabel =>
        ExportTopLeft.HasValue
            ? $"Top Left: {ExportTopLeft.Value.x}, {ExportTopLeft.Value.y}"
            : "Select Export Top Left";

    internal static string BottomRightButtonLabel =>
        ExportBottomRight.HasValue
            ? $"Bottom Right: {ExportBottomRight.Value.x}, {ExportBottomRight.Value.y}"
            : "Select Export Bottom Right";

    internal static void ToggleTopLeft(Action<string> updateLabel)
    {
        ConfigureBound(topLeft: true, updateLabel);
    }

    internal static void ToggleBottomRight(Action<string> updateLabel)
    {
        ConfigureBound(topLeft: false, updateLabel);
    }

    private static void ConfigureBound(
        bool topLeft,
        Action<string> updateLabel)
    {
        int epoch = StructureSaveState.SaveEpoch;
        Vector2Int playerPosition =
            Player.Instance.transform.GetVector2IntPosition();
        PauseMenuManager.Instance.Close();

        void Apply(Vector2Int? position) => SetBound(topLeft, position, updateLabel, epoch);
        List<DialogOption> options = new()
        {
            new DialogOption("Use Player Position", () => Apply(playerPosition)),
            new DialogOption("Click World Tile", () =>
            {
                if (CurrentSession(epoch))
                    Plugin.SelectWorldTile(topLeft ? "top-left" : "bottom-right", position => Apply(position));
            }),
            new DialogOption("Type Coordinates", () =>
            {
                if (!CurrentSession(epoch)) return;
                TextInputUI.Instance.Open(
                    topLeft
                        ? "Top Left Coordinates (x, y)"
                        : "Bottom Right Coordinates (x, y)",
                    IsValidCoordinates,
                    input => { if (TryParseCoordinates(input, out var position)) Apply(position); });
            })
        };

        if ((topLeft && ExportTopLeft.HasValue) ||
            (!topLeft && ExportBottomRight.HasValue))
        {
            options.Add(new DialogOption("Clear", () => Apply(null)));
        }

        options.Add(new DialogOption("Cancel", null));
        DialogBox.Instance.DisplayTextNoDialog(
            topLeft
                ? "Choose the export top-left bound."
                : "Choose the export bottom-right bound.",
            options.ToArray());
    }

    private static IEnumerator ReturnToStructureControls(int epoch)
    {
        // Let the text-input dialog finish releasing exclusive pause-menu mode.
        for (int frame = 0; frame < 300; frame++)
        {
            yield return null;
            if (!CurrentSession(epoch)) yield break;
            if (Silverpine.ModdingTools.InventoryModTools.TryOpen(
                    Plugin.PluginGuid + ".game-controls"))
                yield break;
        }
        Plugin.Log.LogWarning(
            "Could not return to Structure Handler after coordinate entry.");
    }

    private static void SetBound(
        bool topLeft,
        Vector2Int? position,
        Action<string> updateLabel,
        int epoch)
    {
        if (!CurrentSession(epoch)) return;
        if (topLeft)
            ExportTopLeft = position;
        else
            ExportBottomRight = position;

        updateLabel(topLeft
            ? TopLeftButtonLabel
            : BottomRightButtonLabel);
        string corner = topLeft ? "top-left" : "bottom-right";
        UpperNotificationUI.Instance.OneOff(position is Vector2Int cell
            ? $"Export {corner} set to {cell.x}, {cell.y}."
            : $"Export {corner} bound cleared.");
        if (Player.Instance != null) Player.Instance.StartCoroutine(ReturnToStructureControls(epoch));
    }

    private static bool IsValidCoordinates(string input)
    {
        return TryParseCoordinates(input, out _);
    }

    private static bool TryParseCoordinates(
        string input,
        out Vector2Int position)
    {
        position = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        string[] parts = input.Split(
            new[] { ',', ' ' },
            StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out int x) ||
            !int.TryParse(parts[1], out int y) ||
            !StructurePlacementPolicy.Supported(x) || !StructurePlacementPolicy.Supported(y))
            return false;

        position = new Vector2Int(x, y);
        return true;
    }

    internal static void CaptureBaseShed(Plot shedPlot)
    {
        if (BaseShedObjects != null || shedPlot == null) return;
        try
        {
            var baseline = new HashSet<string>(StringComparer.Ordinal);
            foreach (GameObject gameObject in
                     UtilityFunctions.GetGameObjectsWithComponent<ISerializableMonoBehavior>())
            {
                if (gameObject != null && gameObject.activeInHierarchy && gameObject.scene == shedPlot.gameObject.scene &&
                    shedPlot.bounds.Contains(gameObject.transform.GetVector3IntPosition()))
                {
                    baseline.Add(GetObjectSignature(gameObject));
                }
            }
            BaseShedObjects = baseline; // publish only the complete startup snapshot
        }
        catch (Exception exception)
        {
            Plugin.Log.LogError("Could not capture the base shed: " + exception);
        }
    }

    internal static void PromptExport()
    {
        int epoch = StructureSaveState.SaveEpoch;
        PauseMenuManager.Instance.Close();
        TextInputUI.Instance.Open(
            "Structure Export Name",
            IsValidFileName,
            name => AnnounceTransfer(epoch, $"Exporting {name}…", () => Export(name)));
    }

    // Let the status paint first. Never suspend a live transaction or run
    // native serialization on a worker thread.
    private static void AnnounceTransfer(int epoch, string message, Action run)
    {
        if (!CurrentSession(epoch) || !StructureSaveState.TryCurrentTile(out var source)) return;
        if (ActionQueue.Instance == null) { run(); return; }
        UpperNotificationUI.Instance?.OneOff(message);
        ActionQueue.Instance.DoAfterXFrames(2, () =>
        {
            if (!CurrentSession(epoch)) return;
            if (StructureSaveState.Unloading || StructureSaveState.Mutating ||
                !StructureSaveState.TryCurrentTile(out var tile) || source != tile)
            {
                UpperNotificationUI.Instance?.OneOff("Structure operation cancelled: the active area changed. Please retry.");
                return;
            }
            run();
        });
    }

    private static bool IsValidFileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 80)
            return false;

        return value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    private static void Export(string requestedName)
    {
        try
        {
            if (!TryValidateExportBounds(out string boundsError))
            {
                DialogBox.Instance.DisplayTextNoDialog(boundsError);
                return;
            }

            Directory.CreateDirectory(Plugin.StructuresDirectory);
            string cleanName = requestedName.Trim();
            string path = Path.Combine(Plugin.StructuresDirectory, cleanName + ".json");

            List<GameObject> exportCandidates = FindPlayerStructures();
            List<GameObject> objects = exportCandidates
                .Where(gameObject => !IsTerrainObject(gameObject))
                .ToList();
            List<StructureObject> readableObjects = CreateObjectRecords(objects);
            if (ExportTopLeft is Vector2Int top && ExportBottomRight is Vector2Int bottom)
                StructurePlacementPolicy.RequireInsideExportBounds(readableObjects, top.x, top.y, bottom.x, bottom.y);
            List<SupportingTerrain> supportingTerrain =
                FindSupportingTerrain(readableObjects,
                    exportCandidates.Where(IsTerrainObject));
            if (objects.Count == 0 && supportingTerrain.Count == 0)
            {
                DialogBox.Instance.DisplayTextNoDialog(
                    "No player-built structures or placed furniture were found on an owned plot.");
                return;
            }

            StructureFile file = new()
            {
                name = cleanName,
                gameVersion = Application.version,
                exportedUtc = DateTime.UtcNow.ToString("O"),
                supportingTerrain = supportingTerrain,
                objects = readableObjects,
                // Format 3 is fully readable. Keeping a second binary copy can
                // resurrect obsolete records after users edit the JSON.
                serializedObjectsBase64 = ""
            };
            file.occupiedPositions = StructurePlacementPolicy.SavedPositions(file);

            // Destination-specific ground is captured at import time. Keep it
            // in transaction/native-save snapshots, not in portable exports.
            DestinationGroundPolicy.StripExportedHistory(file);
            ValidateImportFiles(new[] { file }); // Never replace a good export with unreconstructible data.
            int epoch = StructureSaveState.SaveEpoch;
            string revision = StructureJsonFile.Revision(path);
            void WriteExport()
            {
                if (!CurrentSession(epoch)) return;
                try
                {
                    StructureJsonFile.Write(path, StringSerializationAPI.Serialize(typeof(StructureFile), file), expectedRevision: revision);
                    DialogBox.Instance.DisplayTextNoDialog(
                        $"Exported {objects.Count} structure/furniture objects and " +
                        $"{supportingTerrain.Count} terrain tiles to <i>\"{path}\"</i>.");
                }
                catch (StructureFileChangedException)
                {
                    DialogBox.Instance.DisplayTextNoDialog("The file changed since export began. Nothing was overwritten. Please export again.");
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogError(exception);
                    DialogBox.Instance.DisplayTextNoDialog("Export failed: " + exception.Message.Truncate(250));
                }
            }

            if (revision != StructureJsonFile.Missing)
            {
                DialogBox.Instance.DisplayTextNoDialog(
                    $"A structure named <i>\"{cleanName}\"</i> already exists. Overwrite it?",
                    new DialogOption("Overwrite", WriteExport),
                    new DialogOption("Cancel", null));
            }
            else
            {
                WriteExport();
            }
        }
        catch (Exception exception)
        {
            Plugin.Log.LogError(exception);
            DialogBox.Instance.DisplayTextNoDialog(
                "Failed to export structures: " + exception.Message.Truncate(200));
        }
    }

    internal static void ValidateReview(StructureReview review)
    {
        if (StructureSaveState.EditBlockReason is string blocked) throw new InvalidOperationException(blocked);
        if (SerializationManager.loadingSave || !StructureSaveState.TryCurrentTile(out var current))
            throw new InvalidOperationException("Wait for the world to finish loading.");
        ValidateImportFiles(review.Files, enforcePlacement: true);
        foreach (var tile in review.Destinations)
            if (!DungeonGenerationManager.Instance.worldTiles.ContainsKey(new Vector2Int(tile.X, tile.Y)))
                throw new InvalidDataException($"Destination world tile {tile} does not exist in this save.");
        StructurePlans.RequireQueueOrder(review.Files.Select(StructurePlans.Partition), StructureSaveState.Pending, (current.x, current.y));
    }

    internal static void ImportReviewed(StructureReview review, int epoch)
    {
        if (!CurrentSession(epoch) || review.Files.Count == 0 || review.Missing.Count != 0) return;
        PauseMenuManager.Instance.Close();
        try
        {
            ValidateReview(review);
            ResolveConflict(review.Files, review.Sources.ToArray(), review.Conflicts,
                new List<(int Winner, int Loser)>(), 0, epoch);
        }
        catch (Exception exception)
        {
            Plugin.Log.LogError(exception);
            DialogBox.Instance.DisplayTextNoDialog("Failed to import structures: " + exception.Message.Truncate(250));
        }
    }

    private static void ResolveConflict(List<StructureFile> files, string[] sources,
        List<(int First, int Second, int Count)> conflicts,
        List<(int Winner, int Loser)> choices, int conflictIndex, int epoch, string explanation = "")
    {
        if (SerializationManager.loadingSave || epoch != StructureSaveState.SaveEpoch) return;
        if (conflictIndex >= conflicts.Count)
        {
            if (!StructureAlgorithms.TryOrder(files.Count, choices, out var order))
                throw new InvalidDataException("Conflicting overwrite choices.");
            AnnounceTransfer(epoch, $"Applying {files.Count} structure file(s)…",
                () => ImportAll(order.Select(index => files[index]).ToList()));
            return;
        }
        var (first, second, count) = conflicts[conflictIndex];
        // Use the same filenames as the selection screen. Copies and renamed
        // blueprints can have identical (or empty) embedded structure names.
        string firstName = Path.GetFileName(sources[first]);
        string secondName = Path.GetFileName(sources[second]);
        void Choose(int winner)
        {
            choices.Add((winner, winner == first ? second : first));
            if (!StructureAlgorithms.TryOrder(files.Count, choices, out _))
            {
                choices.RemoveAt(choices.Count - 1);
                ResolveConflict(files, sources, conflicts, choices, conflictIndex, epoch,
                    "That choice contradicts earlier winners. Choose the other winner or cancel and restart.\n\n");
                return;
            }
            ResolveConflict(files, sources, conflicts, choices, conflictIndex + 1, epoch);
        }
        DialogBox.Instance.DisplayTextNoDialog(
            explanation + $"Conflict {conflictIndex + 1} of {conflicts.Count}: " +
            $"{firstName} and {secondName} overlap at {count} position(s).\n\n" +
            "Which structure should overwrite the other?",
            new DialogOption(firstName + " Wins", () => Choose(first)),
            new DialogOption(secondName + " Wins", () => Choose(second)),
            new DialogOption("Cancel Import", null));
    }

    private static void ImportAll(List<StructureFile> files)
    {
        int applied = 0, queued = 0;
        try
        {
            if (StructureSaveState.EditBlockReason is string blocked) throw new InvalidOperationException(blocked);
            if (!StructureSaveState.TryCurrentTile(out var currentTile))
                throw new InvalidOperationException("Load a game before importing.");
            var plans = files.Select(StructurePlans.Partition).ToList();
            StructurePlans.RequireQueueOrder(plans, StructureSaveState.Pending, (currentTile.x, currentTile.y));
            foreach (var tile in plans.SelectMany(plan => plan.Keys).Distinct())
                if (!DungeonGenerationManager.Instance.worldTiles.ContainsKey(new Vector2Int(tile.X, tile.Y)))
                    throw new InvalidDataException($"Destination world tile ({tile.X}, {tile.Y}) does not exist in this save.");
            var scene = new ImportScene();
            foreach (var parts in plans)
            {
                string importId = Guid.NewGuid().ToString("N");
                // A rejected local section must not leave the other half of
                // this blueprint queued for a later, unexpected world edit.
                if (parts.TryGetValue((currentTile.x, currentTile.y), out var local))
                {
                    ApplyLoadedImport(local, scene);
                    applied++;
                }
                // Partition by anchor. Distant objects never exist in the live
                // scene alongside the destination tile's unloaded saved blob.
                foreach (var part in parts)
                {
                    if (part.Key == (currentTile.x, currentTile.y)) continue;
                    StructureSaveState.Pending.Add(new PendingTileImport
                        { x = part.Key.X, y = part.Key.Y, structure = part.Value, importId = importId });
                    queued++;
                    // Partition and preflight already checked every footprint
                    // against this owner. Don't reconstruct all cells to mark it.
                    Plugin.ProtectedWorldTiles.Add(new Vector2Int(part.Key.X, part.Key.Y));
                }
            }
            DialogBox.Instance.DisplayTextNoDialog(
                $"Imported {applied} loaded tile section(s). Queued {queued} distant section(s); " +
                "they will apply when you enter those world tiles. Save the game to keep these changes.");
        }
        catch (Exception exception)
        {
            Plugin.Log.LogError(exception);
            if (exception is ImportRecoveryException) StructureSaveState.MarkIncompleteRollback();
            DialogBox.Instance.DisplayTextNoDialog($"Import stopped ({applied} section(s) applied, {queued} queued): " + exception.Message.Truncate(300));
        }
    }

    internal static void ApplyLoadedImport(StructureFile file, ImportScene scene)
    {
        if (!StructureSaveState.TryCurrentTile(out var tile))
            throw new InvalidOperationException("Load the destination world tile before importing.");
        StructurePlans.RequireSectionOwner(file, tile.x, tile.y);
        ValidatePlacement(file);
        var occupied = GetOccupiedPositions(file);
        var replacingPrefabs = new HashSet<string>(file.objects.Select(item => item.prefabName)
            .Concat(file.supportingTerrain
                .Select(item => item.prefabName)), StringComparer.OrdinalIgnoreCase);
        var canonicalName = Plugin.RegisteredNameResolver();
        replacingPrefabs.UnionWith(replacingPrefabs.ToArray().Select(canonicalName));
        var originals = CollectObjectsAt(occupied, replacingPrefabs, scene);
        var destinationGround = DestinationGround.Capture(file, originals);
        var cellsWithoutTerrain = DestinationSupportPolicy.GetUnreplacedCells(file,
            occupied.Select(cell => (cell.x, cell.y)),
            (x, y) => (Mathf.RoundToInt(x), Mathf.RoundToInt(y)), StructureEditorUI.GetPlacementSlot);
        // Editor-created furniture (including wells) may have no terrain in
        // its JSON. Snapshot the actual destination layers before clearing them;
        // never invent grass or carry trees/plants along with the ground.
        var incomingWater = new HashSet<(int X, int Y)>();
        var exitNames = replacingPrefabs.Where(name =>
            Plugin.ResolvePrefab(name)?.GetComponent<WorldTileChanger>() != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var replacingExits = new HashSet<Vector2Int>();
        foreach (var item in file.supportingTerrain)
        {
            if (exitNames.Contains(item.prefabName)) replacingExits.Add(new Vector2Int(item.x, item.y));
            if (StructureEditorUI.GetPlacementSlot(item.prefabName) == PlacementSlot.WaterOverlay)
                incomingWater.Add((item.x, item.y));
        }
        foreach (var item in file.objects)
        {
            if (exitNames.Contains(item.prefabName)) replacingExits.Add(Vector2Int.RoundToInt(new Vector2(item.x, item.y)));
            var slot = StructureEditorUI.GetPlacementSlot(item.prefabName);
            if (slot != PlacementSlot.WaterOverlay) continue;
            foreach (var cell in StructurePlacementPolicy.Cells(item))
                incomingWater.Add(cell);
        }
        // Snapshot each original once. Carried layers, suppression and rollback
        // must all see the exact same native component bytes.
        var snapshots = originals.ToDictionary(item => item, CreateObjectRecord);
        var destinationSupport = originals.Where(item =>
        {
            var cell = item.transform.GetVector2IntPosition();
            if (!cellsWithoutTerrain.Contains((cell.x, cell.y))) return false;
            PlacementSlot slot = StructureEditorUI.GetPlacementSlot(Plugin.PrefabNameOf(item));
            // Carry actual ground (even non-prefixed mod floors) and retained
            // water. Do not carry an old grass edge as ground on reimport.
            if (slot != PlacementSlot.Ground && slot != PlacementSlot.WaterOverlay)
                return item.GetComponent<WorldTileChanger>() != null &&
                    !replacingExits.Contains(cell);
            return slot == PlacementSlot.Ground || !incomingWater.Contains((cell.x, cell.y));
        }).Select(item => snapshots[item]).ToList();
        // A water overlay alone carries the destination floor, not a second
        // water overlay. Never introduce a duplicate via carried support either.
        ValidatePlacement(new StructureFile { objects = file.objects.Concat(destinationSupport).ToList(),
            supportingTerrain = file.supportingTerrain });
        // Snapshot before destroying anything. This can fail harmlessly if an
        // original cannot be serialized or reconstructed.
        var backup = snapshots.Values.ToList();
        var removedNonNative = originals.Where(StructureTerrainPersistence.NeedsSupplemental)
            .Select(item => snapshots[item]).ToList();
        ValidateImportFiles(new[] { new StructureFile { objects = backup } });
        string savedState = StructureSaveState.Capture();
        var created = new List<GameObject>();
        bool removingOriginals = false;
        var restoredObjects = new List<GameObject>();
        var suppressed = StructureTerrainPersistence.StageOriginals(snapshots);
        StructureSaveState.Mutating = true;
        try
        {
            ImportTransaction.Execute(() =>
            {
                removingOriginals = true;
                RemoveGameObjects(originals);
                int carriedTerrainCount = InstantiateObjectRecords(destinationSupport, created);
                InstantiateSupportingTerrain(file.supportingTerrain, created);
                InstantiateObjectRecords(file.objects, created);
                // Carried destination floors already contain their own valid
                // deconstruction history; only newly imported floors need rebasing.
                DestinationGround.Apply(created.Skip(carriedTerrainCount), destinationGround);
                RegisterImportedObjects(created);
                ObjectPool.CallStarts();
                scene.IncludeCreated(created);
                StructureSaveState.RemoveAppearances(occupied);
                foreach (var item in created)
                {
                    var appearance = item.GetComponent<StructureInstanceState>()?.Data;
                    if (appearance != null)
                        StructureSaveState.TrackAppearance(item, appearance.prefabName,
                            appearance.spriteVariantIndex, appearance.extender, appearance.lockSpriteVariant);
                }
                ResourceRegeneration.ReplaceImportedResources(occupied, created);
                StructureTerrainPersistence.RecordImport(removedNonNative, created);
                if (occupied.Count != 0) Plugin.ProtectedWorldTiles.Add(tile);
                // Commit the exact footprint only after replacement succeeds.
                // The transaction snapshot restores it if a later step fails.
                StructureSaveState.ImportedCells.Record(occupied.Select(cell => (cell.x, cell.y)));
                suppressed.Commit();
            }, () =>
            {
                try
                {
                    DiscardCreatedObjects(created);
                    if (removingOriginals)
                    {
                        // Remove any originals left after an interrupted removal,
                        // then restore exactly one instance of each snapshot.
                        RemoveGameObjects(originals.Where(item => item != null && item.activeInHierarchy));
                        InstantiateObjectRecords(backup, restoredObjects);
                        RegisterRestoredObjects(restoredObjects);
                        ObjectPool.CallStarts();
                    }
                }
                finally
                {
                    StructureSaveState.RestoreAfterRollback(savedState);
                    StructureTerrainPersistence.AttachExisting(restoredObjects);
                }
            }, GetDisplayName(file));
        }
        catch (ImportRecoveryException)
        {
            // If undo itself failed, some original resident scenery may really
            // be missing. Keep its snapshot for the upcoming save switch.
            suppressed.Commit();
            throw;
        }
        finally
        {
            StructureSaveState.Mutating = false;
            // Also refresh after rollback: removed edges may need rebuilding
            // around the restored originals. Use exact turf cells, not world
            // tile coordinates or a rectangular bounds expansion.
            if (removingOriginals) RequestTileVisualRefresh(occupied);
        }
        RequestDarknessRefresh();
    }

    private static int darknessFrame = -1, darknessEpoch = -1;
    private static void RequestDarknessRefresh()
    {
        // This is presentation work AFTER commit. A missing or replaced scene
        // host must not leave a successful import in the queue to replay.
        try
        {
            var host = WorldInfoManager.Instance;
            var queue = ActionQueue.Instance;
            if (host == null || queue == null) return;
            int epoch = StructureSaveState.SaveEpoch;
            if (darknessFrame == Time.frameCount && darknessEpoch == epoch) return;
            queue.DoAfterXFrames(1, () =>
            {
                if (!CurrentSession(epoch) || host == null || host != WorldInfoManager.Instance) return;
                try { host.CheckDarknessMode(); }
                catch (Exception e) { FrameworkDiagnostics.Report(Plugin.PluginGuid, "refresh imported area darkness", e); }
            });
            darknessFrame = Time.frameCount;
            darknessEpoch = epoch;
        }
        catch (Exception e) { FrameworkDiagnostics.Report(Plugin.PluginGuid, "schedule imported area darkness refresh", e); }
    }

    internal static void RequestTileVisualRefresh(IEnumerable<Vector2Int> cells)
    {
        try
        {
            // The framework waits for native Start/registration/destruction,
            // coalesces overlapping imports, and refreshes border/corner cells.
            ModTileVisuals.RequestRefresh(cells, includeNeighbors: true);
        }
        catch (Exception exception)
        {
            // Visual-service failures must not turn a committed import into a
            // failed pending entry that replaces the structure again next visit,
            // or hide the original exception when a transaction rolls back.
            FrameworkDiagnostics.Report(Plugin.PluginGuid, "refresh edited tile shading", exception);
        }
    }

    private static HashSet<Vector2Int> GetOccupiedPositions(StructureFile file)
    {
        if (file.formatVersion >= 3)
        {
            return StructurePlacementPolicy.DocumentCells(file)
                .Select(c => new Vector2Int(c.X, c.Y))
                .ToHashSet();
        }

        return file.occupiedPositions
            .Select(position => new Vector2Int(position.x, position.y))
            .ToHashSet();
    }

    internal static void ValidateImportFiles(
        IEnumerable<StructureFile> files, bool enforcePlacement = false)
    {
        HashSet<string> missingPrefabs =
            new(StringComparer.OrdinalIgnoreCase);
        var checkedPrefabs = new Dictionary<string, GameObject?>(StringComparer.Ordinal);
        GameObject? Lookup(string name)
        {
            if (checkedPrefabs.TryGetValue(name, out var found)) return found;
            var prefab = Plugin.ResolvePrefab(name);
            if (prefab == null) missingPrefabs.Add(name);
            else if (WorldPrefabPolicy.CannotReconstruct(prefab) is string reason)
                throw new InvalidDataException($"Cannot import '{name}': it {reason}. No tiles were changed by this section.");
            return checkedPrefabs[name] = prefab;
        }
        foreach (StructureFile file in files)
        {
            if (file.formatVersion < 3)
            {
                Convert.FromBase64String(file.serializedObjectsBase64);
                continue;
            }

            StructurePlacementPolicy.ValidateDocumentGeometry(file);
            foreach (StructureObject record in
                     file.objects ?? new List<StructureObject>())
            {
                if (enforcePlacement) StructurePlans.RequireSingleOwner(record);
                ValidateComponentData(record.components, record.prefabName, Lookup(record.prefabName));
            }
            foreach (SupportingTerrain terrain in
                     file.supportingTerrain ?? new List<SupportingTerrain>())
            {
                ValidateComponentData(terrain.components, terrain.prefabName, Lookup(terrain.prefabName));
            }
            if (enforcePlacement) ValidatePlacement(file);
        }

        if (missingPrefabs.Count > 0)
            throw new InvalidDataException(
                "Import cancelled before changing the world because these " +
                "prefabs are unavailable: " +
                string.Join(", ", missingPrefabs.OrderBy(
                    name => name, StringComparer.OrdinalIgnoreCase)));
    }

    private static void ValidatePlacement(StructureFile file)
    {
        string? conflict = StructurePlacementPolicy.FindConflict(file,
            StructureEditorUI.GetPlacementSlot);
        if (conflict != null)
            throw new InvalidDataException("Import cancelled before changing the world. " + conflict);
    }

    internal static void ValidateComponentData(
        IEnumerable<StructureComponent>? components,
        string prefabName, GameObject? prefab)
    {
        foreach (StructureComponent component in
                 components ?? Enumerable.Empty<StructureComponent>())
        {
            if (component == null || string.IsNullOrWhiteSpace(component.type))
                throw new InvalidDataException(
                    $"A component on {prefabName} has no type.");
            Convert.FromBase64String(component.dataBase64 ?? "");
            if (prefab == null) continue;
            BindComponent(prefab, component, prefabName);
        }
    }

    private static string GetDisplayName(StructureFile file)
    {
        return string.IsNullOrWhiteSpace(file.name) ? "Unnamed Structure" : file.name;
    }

    internal static StructureFile ReadFile(string path)
    {
        object? deserialized = StringSerializationAPI.Deserialize(
            typeof(StructureFile), File.ReadAllText(path));
        if (deserialized is not StructureFile file)
            throw new InvalidDataException(
                $"Could not read {Path.GetFileName(path)} as a structure file.");

        if (file.formatVersion < 1 || file.formatVersion > 3)
            throw new InvalidDataException(
                $"Unsupported format version {file.formatVersion} in {Path.GetFileName(path)}.");
        file.objects ??= new List<StructureObject>();
        file.supportingTerrain ??= new List<SupportingTerrain>();
        file.occupiedPositions ??= new List<StructurePosition>();
        file.serializedObjectsBase64 ??= "";
        if (file.formatVersion < 3)
        {
            file.objects = LegacyStructureReader.Read(file.serializedObjectsBase64);
            file.formatVersion = 3;
            file.serializedObjectsBase64 = "";
        }
        if (file.formatVersion >= 3)
        {
            StructurePlacementPolicy.ValidateDocumentGeometry(file);
            var resolve = Plugin.RegisteredNameResolver();
            foreach (var o in file.objects) o.prefabName = resolve(o.prefabName);
            foreach (var t in file.supportingTerrain) t.prefabName = resolve(t.prefabName);
            StructureFileNormalizer.MoveTileObjectsToTerrain(file);
        }
        if (file.objects.Count == 0 && file.supportingTerrain.Count == 0)
            throw new InvalidDataException($"No readable object data in {Path.GetFileName(path)}.");

        // The reviewed import always uses format 3. Derived metadata and
        // planning marks never participate in placement or queue persistence.
        file.occupiedPositions = new();
        file.planningTiles = new();
        return file;
    }

    private static List<GameObject> FindPlayerStructures()
    {
        return GetActiveSerializableObjects()
            // A separately placed edging can have neither native serialization
            // nor a turf registration. Bounded re-export should include our
            // tracked instance, not the transient children spawned by grass.
            .Concat(HasCompleteExportBounds
                ? UnityEngine.Object.FindObjectsOfType<StructureSupplementalInstance>().Select(marker => marker.gameObject)
                : Enumerable.Empty<GameObject>())
            .Where(gameObject =>
                gameObject != null &&
                gameObject.activeInHierarchy &&
                IsInsideSelectedExportBounds(gameObject.transform.GetVector2IntPosition()) &&
                !WorldPrefabPolicy.CharacterOrSystem(gameObject) &&
                (HasCompleteExportBounds ||
                 (gameObject.GetComponent<IPersistentSerializableMonoBehavior>() == null &&
                  gameObject.GetComponent<PersistentEntity>() == null)) &&
                (HasCompleteExportBounds ||
                 (!IsNaturalCliffWall(gameObject) &&
                  BaseShedObjects?.Contains(GetObjectSignature(gameObject)) != true)) &&
                (HasCompleteExportBounds ||
                 WorldInfoManager.Instance.IsOnPlayerOwnedPlot(
                     gameObject.transform.GetVector2IntPosition())) &&
                (HasCompleteExportBounds
                    ? IsBoundedExportFixture(gameObject)
                    : gameObject.GetComponent<Deconstructable>() != null ||
                      gameObject.GetComponent<ConstructionSite>() != null ||
                      gameObject.GetComponent<StructureRailingState>() != null ||
                      gameObject.GetComponent<Sign>() != null ||
                      gameObject.GetComponent<WorldItem>() != null ||
                      IsPlayerPlacedFurniture(gameObject)))
            .Distinct()
            .ToList();
    }

    private static bool IsBoundedExportFixture(GameObject gameObject)
    {
        // A serializable child or transient scene helper isn't automatically
        // an independently reconstructible object.
        return Plugin.ResolvePrefab(Plugin.PrefabNameOf(gameObject)) != null;
    }

    private static bool IsNaturalCliffWall(GameObject gameObject)
    {
        string prefabName = Plugin.PrefabNameOf(gameObject);
        return prefabName.Equals(
                   "prefab_wall_rock_cliff",
                   StringComparison.OrdinalIgnoreCase) ||
               prefabName.Contains(
                   "rock_cliff",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryValidateExportBounds(out string error)
    {
        error = "";
        if (!ExportTopLeft.HasValue && !ExportBottomRight.HasValue)
            return true;

        if (!ExportTopLeft.HasValue || !ExportBottomRight.HasValue)
        {
            error = "Export bounds are incomplete. Select both the top-left and " +
                    "bottom-right bounds, or clear both to export everything.";
            return false;
        }

        Vector2Int topLeft = ExportTopLeft.Value;
        Vector2Int bottomRight = ExportBottomRight.Value;
        if (topLeft.x > bottomRight.x || topLeft.y < bottomRight.y)
        {
            error = "The selected export bounds are reversed. Top-left must be " +
                    "left of and above the bottom-right tile.";
            return false;
        }

        long width = (long)bottomRight.x - topLeft.x + 1;
        long height = (long)topLeft.y - bottomRight.y + 1;
        if (width > 1000000 || height > 1000000 || width * height > 1000000 ||
            bottomRight.x == int.MaxValue || topLeft.y == int.MaxValue)
        {
            error = "Export bounds are too large. Use a rectangle of at most 1,000,000 cells.";
            return false;
        }

        return true;
    }

    private static bool IsInsideSelectedExportBounds(Vector2Int position)
    {
        if (!ExportTopLeft.HasValue && !ExportBottomRight.HasValue)
            return true;
        if (!ExportTopLeft.HasValue || !ExportBottomRight.HasValue)
            return false;

        Vector2Int topLeft = ExportTopLeft.Value;
        Vector2Int bottomRight = ExportBottomRight.Value;
        return position.x >= topLeft.x &&
               position.x <= bottomRight.x &&
               position.y <= topLeft.y &&
               position.y >= bottomRight.y;
    }

    private static List<SupportingTerrain> FindSupportingTerrain(
        IEnumerable<StructureObject> objects,
        IEnumerable<GameObject> terrainCandidates)
    {
        List<SupportingTerrain> result = new();
        HashSet<(int, int, string)> seen = new();
        foreach (var terrain in terrainCandidates)
            AddTerrainRecord(result, seen, terrain,
                terrain.transform.GetVector2IntPosition());
        // Export already verified every footprint lies inside the bounds.
        // Only an unbounded export needs a separate lookup under each object.
        if (!HasCompleteExportBounds)
        {
            foreach (var cell in objects.SelectMany(StructurePlacementPolicy.Cells).Distinct())
            {
                var position = new Vector2Int(cell.X, cell.Y);
                if (!Turfs.TryGetTurfGameObjects(position, out var items)) continue;
                foreach (var item in items)
                    if (IsTerrainObject(item) && item.GetComponent<PersistentEntity>() == null)
                        AddTerrainRecord(result, seen, item, position);
            }
        }
        else
        {
            Vector2Int topLeft = ExportTopLeft.GetValueOrDefault();
            Vector2Int bottomRight = ExportBottomRight.GetValueOrDefault();
            for (int x = topLeft.x; x <= bottomRight.x; x++)
            {
                for (int y = bottomRight.y; y <= topLeft.y; y++)
                {
                    Vector2Int position = new(x, y);
                    if (!Turfs.TryGetTurfGameObjects(position, out var items)) continue;
                    foreach (GameObject gameObject in items)
                    {
                        if (IsTerrainObject(gameObject)) AddTerrainRecord(result, seen, gameObject, position);
                    }
                }
            }
        }

        return result;
    }

    private static void AddTerrainRecord(
        List<SupportingTerrain> result,
        HashSet<(int, int, string)> seen,
        GameObject gameObject,
        Vector2Int position)
    {
        if (!IsInsideSelectedExportBounds(position) || !gameObject.activeInHierarchy ||
            gameObject.transform.GetVector2IntPosition() != position || WorldPrefabPolicy.CharacterOrSystem(gameObject)) return;
        string prefabName = Plugin.PrefabNameOf(gameObject);
        if (!WaterExportPolicy.ShouldIncludeTerrain(prefabName, Plugin.ExportOtherWaterTiles.Value))
            return;
        if (!seen.Add((position.x, position.y, prefabName.ToLowerInvariant())))
            return;

        result.Add(new SupportingTerrain
        {
            prefabName = prefabName,
            x = position.x,
            y = position.y,
            z = gameObject.transform.position.z,
            spriteVariantIndex = GetCurrentSpriteVariantIndex(gameObject, prefabName),
            lockSpriteVariant = gameObject.GetComponent<StructureInstanceState>()?.Data?.lockSpriteVariant ?? false,
            hasMapZoneName =
                TryGetMapZoneName(gameObject, out string zoneName),
            mapZoneName = zoneName,
            components = CreateComponentRecords(gameObject)
        });
    }

    private static void InstantiateSupportingTerrain(
        IEnumerable<SupportingTerrain> supportingTerrain,
        ICollection<GameObject> createdObjects)
    {
        if (supportingTerrain == null)
            return;

        foreach (SupportingTerrain terrain in supportingTerrain)
        {
            GameObject? prefab = Plugin.ResolvePrefab(terrain.prefabName);
            if (prefab == null)
                throw new InvalidDataException("Missing supporting terrain prefab: " + terrain.prefabName);

            GameObject gameObject = UnityEngine.Object.Instantiate(
                prefab,
                new Vector3(terrain.x, terrain.y, terrain.z),
                prefab.transform.rotation);
            createdObjects.Add(gameObject);
            ImportedPrefabLifecycle.PrepareForPlacement(gameObject, prefab.name);
            ApplyComponentRecords(
                gameObject, terrain.components, terrain.prefabName);
            if (terrain.hasMapZoneName)
                SetMapZoneName(gameObject, terrain.mapZoneName);
            WorldPrefabPolicy.RequirePlacedInstance(gameObject, prefab, Plugin.TemplateOf);
            StructureSaveState.TrackAppearance(gameObject, terrain.prefabName,
                terrain.spriteVariantIndex, false, terrain.lockSpriteVariant);
        }
    }

    internal static List<StructureObject> CreateObjectRecords(IEnumerable<GameObject> gameObjects) =>
        gameObjects.Select(CreateObjectRecord).ToList();

    internal static StructureObject CreateObjectRecord(GameObject gameObject)
    {
        Vector3 position = gameObject.transform.position;
        bool hasSignMessage = TryGetEditableSignMessage(
            gameObject, out string signMessage);
        bool hasZoneName = TryGetMapZoneName(
            gameObject, out string zoneName);
        Turnable turnable =
            gameObject.GetComponentInChildren<Turnable>(true);
        string name = Plugin.PrefabNameOf(gameObject);
        int rotation = turnable != null ? turnable.GetIndex() : -1;
        StructureObject record = new()
        {
            prefabName = name,
            x = position.x,
            y = position.y,
            z = position.z,
            npcInteractionRangeExtender =
                gameObject.GetComponentInChildren<NPCInteractionRangeExtender>(
                    includeInactive: true) != null,
            turnableIndex = rotation,
            spriteVariantIndex =
                turnable == null
                    ? GetCurrentSpriteVariantIndex(gameObject, name)
                    : -1,
            lockSpriteVariant = gameObject.GetComponent<StructureInstanceState>()?.Data?.lockSpriteVariant ?? false,
            hasEditableSignMessage = hasSignMessage,
            signMessage = signMessage,
            hasMapZoneName = hasZoneName,
            mapZoneName = zoneName,
            occupiedOffsets = StructureEditorUI.GetPrefabOccupiedOffsets(name, rotation)
        };

        record.components = CreateComponentRecords(gameObject);
        return record;
    }

    private static List<StructureComponent> CreateComponentRecords(
        GameObject gameObject)
    {
        List<StructureComponent> result = new();
        // The hierarchy walk already yields components in their local order.
        // Count exact types per child, including repeated components, instead
        // of fetching and filtering the whole component array for every field.
        var indices = new Dictionary<(GameObject, Type), int>();
        foreach (var unityComponent in gameObject.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (unityComponent is not ISerializableMonoBehavior component) continue;
            Type type = component.GetType();
            var key = (unityComponent.gameObject, type);
            indices.TryGetValue(key, out int componentIndex);
            indices[key] = componentIndex + 1;
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            component.Serialize(writer);
            writer.Flush();
            result.Add(new StructureComponent
            {
                type = (type.FullName ?? type.Name) + ", " +
                       type.Assembly.GetName().Name,
                hierarchyPath = GetHierarchyPath(
                    gameObject.transform, unityComponent.transform),
                componentIndex = componentIndex,
                dataBase64 = Convert.ToBase64String(stream.GetBuffer(), 0, checked((int)stream.Length))
            });
        }

        return result;
    }

    internal static string GetHierarchyPath(
        Transform root, Transform target)
    {
        if (target == root)
            return "";
        Stack<int> indices = new();
        Transform? current = target;
        while (current != null && current != root)
        {
            indices.Push(current.GetSiblingIndex());
            current = current.parent;
        }
        return current == root
            ? string.Join("/", indices)
            : "";
    }

    private static Transform? ResolveHierarchyPath(
        Transform root, string hierarchyPath)
    {
        if (string.IsNullOrWhiteSpace(hierarchyPath))
            return root;
        Transform current = root;
        foreach (string part in hierarchyPath.Split('/'))
        {
            if (!int.TryParse(
                    part,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int siblingIndex) ||
                siblingIndex < 0 ||
                siblingIndex >= current.childCount)
                return null;
            current = current.GetChild(siblingIndex);
        }
        return current;
    }

    private static ISerializableMonoBehavior BindComponent(GameObject instance, StructureComponent record,
        string prefabName)
    {
        if (record == null) throw new InvalidDataException($"Missing component record on {prefabName}.");
        var target = ResolveHierarchyPath(instance.transform, record.hierarchyPath) ??
            throw new InvalidDataException($"Missing component path '{record.hierarchyPath}' on {prefabName}.");
        return SavedComponentBinding.Select(target.GetComponents<MonoBehaviour>().OfType<ISerializableMonoBehavior>(), record, prefabName);
    }

    private static void ApplyComponentRecords(
        GameObject gameObject,
        IEnumerable<StructureComponent>? savedComponents,
        string prefabName)
    {
        if (savedComponents == null || savedComponents is ICollection<StructureComponent> {Count: 0}) return;
        foreach (var entry in SavedComponentBinding.FinalWrites(savedComponents,
                     record => BindComponent(gameObject, record, prefabName)))
        {
            byte[] data = Convert.FromBase64String(
                entry.Record.dataBase64 ?? "");
            using MemoryStream stream = new(data);
            using BinaryReader reader = new(stream);
            entry.Target.Deserialize(reader);
        }
    }

    internal static int InstantiateObjectRecords(
        IEnumerable<StructureObject> records,
        ICollection<GameObject> createdObjects)
    {
        int count = 0;
        foreach (StructureObject record in records)
        {
            GameObject? prefab = Plugin.ResolvePrefab(record.prefabName);
            if (prefab == null)
                throw new InvalidDataException("Missing prefab: " + record.prefabName);

            Vector3 position = new(record.x, record.y, record.z);
            GameObject gameObject;
            if (ObjectPool.IsObjectPoolTarget(prefab))
            {
                gameObject = ObjectPool.Claim(prefab, position);
            }
            else
            {
                gameObject = UnityEngine.Object.Instantiate(
                    prefab, position, prefab.transform.rotation);
            }
            createdObjects.Add(gameObject);
            ImportedPrefabLifecycle.PrepareForPlacement(gameObject, prefab.name);
            ApplyComponentRecords(
                gameObject, record.components, record.prefabName);

            Turnable importedTurnable =
                gameObject.GetComponentInChildren<Turnable>(true);
            if (record.turnableIndex >= 0 &&
                importedTurnable != null)
            {
                importedTurnable.SetRotation(record.turnableIndex);
            }

            if (record.hasEditableSignMessage)
                SetEditableSignMessage(gameObject, record.signMessage);
            if (record.hasMapZoneName)
                SetMapZoneName(gameObject, record.mapZoneName);
            WorldPrefabPolicy.RequirePlacedInstance(gameObject, prefab, Plugin.TemplateOf);
            StructureSaveState.TrackAppearance(gameObject, record.prefabName,
                record.spriteVariantIndex, record.npcInteractionRangeExtender, record.lockSpriteVariant);
            count++;
        }

        return count;
    }

    private static int GetCurrentSpriteVariantIndex(GameObject gameObject, string prefabName)
    {
        Sprite[] variants =
            StructureEditorUI.GetSpriteVariantsForPrefab(prefabName);
        if (variants.Length < 2)
            return -1;

        SpriteRenderer renderer =
            gameObject.GetComponentsInChildren<SpriteRenderer>(true)
                .FirstOrDefault(candidate =>
                    candidate.enabled && candidate.sprite != null);
        return renderer == null
            ? -1
            : Array.IndexOf(variants, renderer.sprite);
    }

    internal static void ApplySpriteVariantNow(
        GameObject gameObject, string prefabName, int spriteVariantIndex, TemporarySpriteOverride<SpriteRenderer, Sprite> paint)
    {
        if (spriteVariantIndex < 0 ||
            gameObject.GetComponentInChildren<Turnable>(true) != null)
            return;

        Sprite[] variants =
            StructureEditorUI.GetSpriteVariantsForPrefab(prefabName);
        if (variants.Length == 0)
            return;

        SpriteRenderer renderer =
            gameObject.GetComponentsInChildren<SpriteRenderer>(true)
                .FirstOrDefault(candidate =>
                    candidate.enabled && candidate.sprite != null);
        if (renderer == null)
            return;

        int index = (spriteVariantIndex % variants.Length +
                     variants.Length) % variants.Length;
        paint.Paint(renderer, variants[index]);
        // This path is only for exceptional overrides. Ordinary variants are
        // applied to their native serialized component by NativeAppearance.
    }

    private static bool TryGetEditableSignMessage(
        GameObject gameObject, out string message)
    {
        foreach (Component component in new Component[]
                 {
                     gameObject.GetComponentInChildren<Sign>(true),
                     gameObject.GetComponentInChildren<SimpleSign>(true)
                 })
        {
            if (component != null &&
                TryGetStringField(component, "message", out message))
                return true;
        }

        message = "";
        return false;
    }

    private static void SetEditableSignMessage(
        GameObject gameObject, string message)
    {
        foreach (Component component in new Component[]
                 {
                     gameObject.GetComponentInChildren<Sign>(true),
                     gameObject.GetComponentInChildren<SimpleSign>(true)
                 })
        {
            if (component != null)
                SetStringField(component, "message", message);
        }
    }

    private static bool TryGetMapZoneName(
        GameObject gameObject, out string zoneName)
    {
        MapZone mapZone = gameObject.GetComponentInChildren<MapZone>(true);
        if (mapZone != null &&
            TryGetStringField(mapZone, "zoneName", out zoneName))
            return true;

        zoneName = "";
        return false;
    }

    private static void SetMapZoneName(
        GameObject gameObject, string zoneName)
    {
        MapZone mapZone = gameObject.GetComponentInChildren<MapZone>(true);
        if (mapZone != null && !GrassZoneLifecycle.ApplyImported(mapZone, zoneName))
            SetStringField(mapZone, "zoneName", zoneName);
    }

    private static bool TryGetStringField(
        Component component, string fieldName, out string value)
    {
        FieldInfo field = component.GetType().GetField(
            fieldName,
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic);
        if (field?.GetValue(component) is string text)
        {
            value = text;
            return true;
        }

        value = "";
        return false;
    }

    private static void SetStringField(
        Component component, string fieldName, string value)
    {
        FieldInfo field = component.GetType().GetField(
            fieldName,
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic);
        field?.SetValue(component, value ?? "");
    }

    private static bool IsPlayerPlacedFurniture(GameObject gameObject)
    {
        Pickupable pickupable = gameObject.GetComponent<Pickupable>();

        // Pickupable.owned means the furnishing still belongs to the world/NPC
        // and cannot be picked up. The placement code explicitly sets it false
        // when the player places the furnishing.
        return pickupable != null && !pickupable.owned;
    }

    // Lifetime is exactly one synchronous batch. Build this lazily (never
    // for distant-only imports), and update it before the next section.
    internal sealed class ImportScene
    {
        private readonly Dictionary<Vector2Int, HashSet<GameObject>> cells = new();
        private bool ready;
        private void Add(GameObject go)
        {
            var cell = go.transform.GetVector2IntPosition();
            if (!cells.TryGetValue(cell, out var entries)) cells[cell] = entries = new();
            entries.Add(go);
        }
        private void EnsureLoaded()
        {
            if (!ready)
            {
                foreach (var go in GetActiveSerializableObjects()) Add(go);
                foreach (var marker in UnityEngine.Object.FindObjectsOfType<StructureSupplementalInstance>()) Add(marker.gameObject);
                ready = true;
            }
        }
        internal IEnumerable<GameObject> At(HashSet<Vector2Int> positions)
        {
            EnsureLoaded();
            foreach (var cell in positions)
                if (cells.TryGetValue(cell, out var entries))
                    foreach (var go in entries) yield return go;
        }
        internal void IncludeCreated(List<GameObject> created)
        {
            foreach (var go in created)
            {
                if (go == null || !go.activeInHierarchy) continue;
                Add(go);
                if (go.transform.childCount == 0) continue;
                foreach (var component in go.GetComponentsInChildren<MonoBehaviour>())
                    if (component is ISerializableMonoBehavior) Add(component.gameObject);
            }
        }
    }

    private static HashSet<GameObject> CollectObjectsAt(
        HashSet<Vector2Int> positions, HashSet<string> replacingPrefabs, ImportScene scene)
    {
        HashSet<GameObject> existing = new();
        foreach (Vector2Int position in positions)
        {
            if (!Turfs.TryGetTurfGameObjects(position, out var occupants)) continue;
            foreach (GameObject gameObject in occupants)
            {
                // A stale turf registration cannot authorize removing a
                // pooled or moved instance at an unrelated coordinate.
                if (gameObject == null || existing.Contains(gameObject) || !gameObject.activeInHierarchy ||
                    gameObject.transform.GetVector2IntPosition() != position ||
                    WorldPrefabPolicy.ProtectedFromRemoval(gameObject))
                    continue;

                if (IsTerrainObject(gameObject) ||
                    gameObject.GetComponentInChildren<ISerializableMonoBehavior>(true) != null ||
                    gameObject.GetComponent<StructureSupplementalInstance>() != null ||
                    replacingPrefabs.Contains(Plugin.PrefabNameOf(gameObject)) ||
                    IsVegetation(gameObject))
                    existing.Add(gameObject);
            }
        }

        // An object instantiated on a world tile other than the player's
        // current tile may not be present in Turfs yet. Scan serialized scene
        // objects and our supplemental instances as well so later imports can
        // replace them instead of creating an invisible/off-tile stack. Wells
        // have no native serializable component, unlike most furniture.
        foreach (GameObject gameObject in scene.At(positions))
        {
            if (gameObject == null || existing.Contains(gameObject) || !gameObject.activeInHierarchy ||
                !positions.Contains(
                    gameObject.transform.GetVector2IntPosition()) ||
                WorldPrefabPolicy.ProtectedFromRemoval(gameObject))
                continue;

            existing.Add(gameObject);
        }

        return existing;
    }

    private static bool IsVegetation(GameObject item) =>
        item.GetComponent<Tree>() != null ||
        item.name.ContainsAnyIgnoreCase("grass", "tree", "bush", "plant", "herb", "crop");

    internal static void RemoveGameObjects(IEnumerable<GameObject> gameObjects) =>
        RemoveInstances(gameObjects, discardInactiveClones: false);

    // Only for instances allocated by the operation being rolled back. A mod
    // restore callback can throw before activating its fresh clone.
    internal static void DiscardCreatedObjects(IEnumerable<GameObject> ownedClones) =>
        RemoveInstances(ownedClones, discardInactiveClones: true);

    private static void RemoveInstances(IEnumerable<GameObject> gameObjects, bool discardInactiveClones)
    {
        var pending = PendingPoolStarts.GetValue(null) as List<IObjectPoolCompliant>;
        foreach (GameObject gameObject in gameObjects
                     .Where(item => item != null)
                     .Distinct())
        {
            if (!gameObject.activeInHierarchy && (!discardInactiveClones || !gameObject.scene.IsValid() ||
                StructureReleasedPoolSavePatch.IsAlreadyReleased(gameObject))) continue;
            // Released pool entries must not receive a deferred pool Start.
            if (pending != null && pending.Count > 0)
            {
                var callbacks = new HashSet<IObjectPoolCompliant>(
                    gameObject.GetComponentsInChildren<IObjectPoolCompliant>(true));
                pending.RemoveAll(callbacks.Contains);
            }
            if (ObjectPool.IsObjectPoolTarget(gameObject))
            {
                ObjectPool.Release(gameObject);
            }
            else
            {
                // Tile registries unregister in OnDestroy. Transaction backups
                // exist before this point; complete removal before replacements Awake.
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }
    }

    private static void RegisterImportedObjects(
        IEnumerable<GameObject> gameObjects)
    {
        RegisterRestoredObjects(gameObjects);
    }

    internal static void RegisterRestoredObjects(IEnumerable<GameObject> gameObjects)
    {
        foreach (TurfRegistrar registrar in gameObjects
                     .Where(item => item != null)
                     .SelectMany(item =>
                         item.GetComponentsInChildren<TurfRegistrar>(false))
                     .Where(item => item != null)
                     .Distinct())
        {
            TurfRegistrationLifecycle.RegisterIfLive(registrar);
        }
    }

    private static string GetObjectSignature(GameObject gameObject)
    {
        Vector2Int position = gameObject.transform.GetVector2IntPosition();
        return Plugin.PrefabNameOf(gameObject) + "|" +
               position.x + "|" + position.y;
    }

    internal static bool IsTerrainObject(GameObject gameObject)
    {
        if (gameObject == null) return false;
        string prefabName = Plugin.PrefabNameOf(gameObject);
        return (StructurePlacementPolicy.IsTerrainRecordName(prefabName) ||
                gameObject.GetComponent<GrassTileHandler>() != null) &&
               gameObject.GetComponent<Door>() == null;
    }

    internal static HashSet<GameObject> GetActiveSerializableObjects() =>
        UnityEngine.Object.FindObjectsOfType<MonoBehaviour>()
            .OfType<ISerializableMonoBehavior>()
            .OfType<Component>()
            .Where(component => component != null && component.gameObject.activeInHierarchy)
            .Select(component => component.gameObject).ToHashSet();

}
