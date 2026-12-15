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

internal static class ResourceRegeneration
{
    private static Dictionary<string, RegeneratingResourceMarker> Markers =
        new(StringComparer.OrdinalIgnoreCase);
    internal static IEnumerable<RegeneratingResourceMarker> Records => Markers.Values;
    internal static void Reset() => Markers.Clear();
    internal static void Restore(Dictionary<string, RegeneratingResourceMarker> validated) => Markers = validated;
    internal static void ReplaceImportedResources(HashSet<Vector2Int> occupied,
        IEnumerable<GameObject> importedObjects)
    {
        foreach (string key in Markers.Where(pair => occupied.Contains(Cell(pair.Value)))
                     .Select(pair => pair.Key).ToArray())
            Markers.Remove(key);
        foreach (GameObject gameObject in importedObjects)
        {
            if (!TryCreateMarker(gameObject, out var marker)) continue;
            marker.lastCheckedDay = WorldInfoManager.Instance.GetCurrentDay();
            Markers[Key(marker)] = marker;
        }
    }
    internal static void RemoveMarkersForWorldTiles(HashSet<Vector2Int> tiles)
    {
        foreach (string key in Markers.Where(pair => tiles.Contains(Plugin.GetWorldTile(
                     new Vector2(pair.Value.x, pair.Value.y))))
                     .Select(pair => pair.Key).ToArray())
            Markers.Remove(key);
    }
    internal static void ProcessLoadedTile()
    {
        if (Markers.Count == 0 || !StructureSaveState.TryCurrentTile(out var tile)) return;
        int day = WorldInfoManager.Instance.GetCurrentDay();
        var due = Markers.Values.Where(marker => marker.lastCheckedDay < day &&
            Plugin.GetWorldTile(new Vector2(marker.x, marker.y)) == tile).ToArray();
        if (due.Length == 0) return;
        var scene = StructureTransfer.GetActiveSerializableObjects();
        var occupied = new HashSet<Vector2Int>();
        foreach (GameObject item in scene)
        {
            if (IsRenewable(item))
                occupied.Add(item.transform.GetVector2IntPosition());
            else if (!StructureTransfer.IsTerrainObject(item) &&
                    (item.GetComponentInChildren<Deconstructable>(true) != null ||
                     item.GetComponentInChildren<ConstructionSite>(true) != null ||
                     item.GetComponentInChildren<Door>(true) != null ||
                     item.GetComponentInChildren<Window>(true) != null ||
                     item.GetComponentInChildren<Pickupable>(true) != null ||
                     item.GetComponentInChildren<Sign>(true) != null))
            {
                var position = item.transform.GetVector2IntPosition();
                List<StructurePosition> offsets;
                try { offsets = StructureEditorUI.GetPrefabOccupiedOffsets(Plugin.PrefabNameOf(item),
                    item.GetComponentInChildren<Turnable>(true)?.GetIndex() ?? -1); }
                catch (InvalidDataException e)
                {
                    Plugin.Log.LogWarning($"Resource regeneration skipped for {tile}: {e.Message}");
                    return; // Cannot safely spawn into an unknown building footprint.
                }
                foreach (var offset in offsets)
                    occupied.Add(position + new Vector2Int(offset.x, offset.y));
            }
        }
        bool spawnedAny = false;
        foreach (var marker in due)
        {
            if (occupied.Contains(Cell(marker)))
            {
                marker.lastCheckedDay = day;
                continue;
            }
            var prefab = Plugin.ResolvePrefab(marker.prefabName);
            // A missing/replaced mod prefab must not turn a saved herb or
            // ore marker into a spawner for an unrelated world object.
            if (prefab == null || !IsRenewable(prefab) || WorldPrefabPolicy.ProtectedFromRemoval(prefab)) continue;
            GameObject? spawned = null;
            try
            {
                spawned = ObjectPool.IsObjectPoolTarget(prefab)
                    ? ObjectPool.Claim(prefab, new Vector3(marker.x, marker.y, marker.z))
                    : UnityEngine.Object.Instantiate(prefab,
                        new Vector3(marker.x, marker.y, marker.z), prefab.transform.rotation);
                ImportedPrefabLifecycle.Prepare(spawned, prefab.name);
                if (!spawned.activeInHierarchy)
                    throw new InvalidOperationException("Resource prefab did not activate: " + marker.prefabName);
                StructureTransfer.RegisterRestoredObjects(new[] { spawned });
                spawnedAny = true;
                occupied.Add(Cell(marker));
                marker.lastCheckedDay = day;
            }
            catch (Exception exception)
            {
                if (spawned != null) StructureTransfer.DiscardCreatedObjects(new[] { spawned });
                Plugin.Log.LogError("Could not restore imported resource: " + exception);
            }
        }
        if (spawnedAny) ObjectPool.CallStarts();
    }
    private static bool IsRenewable(GameObject item)
    {
        var node = item.GetComponentInChildren<ResourceNode>(true);
        return node != null && node.resourceNodeType is ResourceNodeType.Herb or ResourceNodeType.Ore;
    }
    private static bool TryCreateMarker(GameObject gameObject, out RegeneratingResourceMarker marker)
    {
        marker = null!;
        if (gameObject == null || !gameObject.activeInHierarchy) return false;
        if (!IsRenewable(gameObject)) return false;
        var position = gameObject.transform.position;
        marker = new RegeneratingResourceMarker
        {
            prefabName = Plugin.PrefabNameOf(gameObject),
            x = position.x, y = position.y, z = position.z
        };
        return !string.IsNullOrWhiteSpace(marker.prefabName);
    }
    private static Vector2Int Cell(RegeneratingResourceMarker marker) =>
        new(Mathf.RoundToInt(marker.x), Mathf.RoundToInt(marker.y));
    private static string Key(RegeneratingResourceMarker marker) =>
        PreparedWorldState.ResourceKey(marker);
}
