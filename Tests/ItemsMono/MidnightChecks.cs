using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using StructureHandler;
using UnityEngine;

internal static class MidnightChecks
{
    public static void Run(Action<bool, string> check)
    {
        var assembly = typeof(StructureItemQuality).Assembly;
        Type PluginType(string name) => assembly.GetType("StructureHandler." + name, true);
        object Static(string owner, string field) => AccessTools.Field(PluginType(owner), field).GetValue(null);
        var pending = (IList)Static("StructureSaveState", "Pending");
        var protectedTiles = (HashSet<Vector2Int>)Static("Plugin", "ProtectedWorldTiles");
        var buildable = (HashSet<Vector2Int>)Static("Plugin", "BuildableWorldTiles");
        var manager = (DungeonGenerationManager)FormatterServices.GetUninitializedObject(typeof(DungeonGenerationManager));
        manager.worldTiles = new Dictionary<Vector2Int, WorldTile>();
        Vector2Int Add(int x, bool dungeon = false)
        {
            var cell = new Vector2Int(x, 0);
            var tile = new WorldTile { position = cell };
            if (dungeon) tile.generator = (WorldTileGenerator)FormatterServices.GetUninitializedObject(typeof(SwampTempleTileGenerator));
            manager.worldTiles[cell] = tile;
            var entry = Activator.CreateInstance(PluginType("PendingTileImport"));
            entry.GetType().GetField("x").SetValue(entry, x);
            pending.Add(entry);
            return cell;
        }
        var kept = Add(1);
        var cleared = Add(-1);
        var expired = Add(100, true);
        var active = Add(110, true);
        protectedTiles.UnionWith(new[] { kept, expired, active });
        buildable.UnionWith(protectedTiles);
        var midnight = PluginType("StructureMidnightPatch");
        var clearHook = Harmony.CreateAndPatchAll(PluginType("WorldTileClearSerializedBlobPatch"), "structurehandler.tests.tile");
        var hook = Harmony.CreateAndPatchAll(midnight, "structurehandler.tests.midnight");
        // This native setter is tiny enough to inline into Run before the
        // hooks are installed. Invoke its patched entry point explicitly.
        var clear = AccessTools.Method(typeof(WorldTile), "ClearSerializedBlob");
        try
        {
            object[] args = { manager, null };
            AccessTools.Method(midnight, "Prefix").Invoke(null, args);
            clear.Invoke(manager.worldTiles[kept], null);
            clear.Invoke(manager.worldTiles[cleared], null);
            clear.Invoke(manager.worldTiles[expired], null);
            check(pending.Count == 4, "Midnight holds clears for one cleanup pass.");
            manager.worldTiles.Remove(expired);
            AccessTools.Method(midnight, "Finalizer").Invoke(null, args);
            check(pending.Count == 2 && protectedTiles.SetEquals(new[] { kept, active }) && buildable.SetEquals(protectedTiles),
                $"Only a removed dungeon loses its permissions; protected and retained world tiles survive ({pending.Count} queued, {protectedTiles.Count} protected).");
            protectedTiles.Remove(kept);
            clear.Invoke(manager.worldTiles[kept], null);
            check(pending.Count == 1, "Standalone tile clears run immediately after a midnight batch.");
            // The native callback runs after clears but before dungeon removal.
            // Its exception must not strand the batch or broaden its cleanup.
            Add(-2);
            manager.OnDynamicTilesCleared += () => throw new InvalidOperationException("simulated subscriber failure");
            bool failed = false;
            try { AccessTools.Method(typeof(DungeonGenerationManager), "OnNewDay").Invoke(manager, new object[] { 2 }); }
            catch (TargetInvocationException e) when (e.InnerException?.Message == "simulated subscriber failure") { failed = true; }
            check(failed && pending.Count == 1 && (int)pending[0].GetType().GetField("x").GetValue(pending[0]) == 110,
                "A failed native day change flushes completed clears and keeps the surviving dungeon.");
        }
        finally
        {
            clearHook.UnpatchSelf(); hook.UnpatchSelf();
            pending.Clear(); protectedTiles.Clear(); buildable.Clear();
        }
    }
}
