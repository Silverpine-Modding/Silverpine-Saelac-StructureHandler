using StructureHandler;

internal static class StructureWorkflowChecks
{
    private static StructureFile Sample() => new()
    {
        name = "Garden",
        objects = new() { new() { prefabName = "missing", x = 10, y = -2, z = 1,
            occupiedOffsets = new() { new(), new() { x = 1 } },
            components = new() { new() { type = "Sign", dataBase64 = "QQ==" } } } },
        supportingTerrain = new() { new() { prefabName = "ground", x = 10, y = -2, z = 1 } },
        planningTiles = new() { new() { x = 9999 } }
    };

    internal static void Run(Action<string, Action> test, Action<bool> check)
    {
        test("Document positions merge layered and fractional footprints, not planning marks or stale positions", () =>
        {
            var file = Sample();
            file.objects[0].x = 10.5f;
            file.objects[0].occupiedOffsets.Add(new() { x = 1 });
            file.supportingTerrain.Add(new() { prefabName = "prefab_tile_water_bathhouse", x = 10, y = -2 });
            file.supportingTerrain.Add(new() { x = -51, y = 50 });
            file.supportingTerrain.Add(new() { x = 10, y = -3 });
            file.occupiedPositions.Add(new() { x = 42 });
            var saved = StructurePlacementPolicy.SavedPositions(file);
            check(saved.Select(p => (p.x, p.y)).SequenceEqual(new[] { (-51,50), (10,-3), (10,-2), (11,-2) }));
            check(file.occupiedPositions.Single().x == 42);
        });
        test("Painting floor and bath tracks both edits, leaves walls untouched and undoes the whole stroke", () =>
        {
            var file = Sample();
            file.objects[0].prefabName = "prefab_wall_rock";
            file.supportingTerrain[0].prefabName = "prefab_tile_wood";
            file.supportingTerrain.Add(new() { prefabName = "prefab_tile_water_bathhouse", x = 10, y = -2 });
            var entries = new List<Tuple<bool, int>> { Tuple.Create(true, 0), Tuple.Create(true, 1), Tuple.Create(false, 0) };
            var edits = new HashSet<object>();
            var history = new EditorDocumentHistory();
            history.Reset(file);
            var wall = history.Current!.objects[0];
            check(ZonePreview.CanPatchPaintedCell(file, entries));
            check(ZonePainting.Apply(file, entries, "Spa", edits) == 2);
            check(ZonePainting.Apply(file, entries, "Spa", edits) == 0);
            check(edits.Count == 2 && file.supportingTerrain.All(edits.Contains));
            history.Record(file, edits);
            check(ReferenceEquals(wall, history.Current!.objects[0]) && !wall.hasMapZoneName);
            check(ZonePreview.Build(history.Current)[(10, -2)] == "Spa");
            check(history.Undo()!.supportingTerrain.All(t => !t.hasMapZoneName));
            check(history.Redo()!.supportingTerrain.All(t => t.mapZoneName == "Spa"));
            file.objects[0].prefabName = "prefab_tile_wood";
            check(!ZonePreview.CanPatchPaintedCell(file, entries));
        });
        test("Tracked plan recolor, erase and clear restore the previous colors and order", () =>
        {
            var file = Sample();
            file.planningTiles.Add(new() { x = -2, color = "#FFFFFF" });
            var history = new EditorDocumentHistory();
            history.Reset(file);
            var mark = file.planningTiles[1];
            mark.color = "#FF0000";
            file.planningTiles.RemoveAt(0);
            history.Record(file, new() { mark });
            file.planningTiles.Clear();
            history.Record(file, new());
            check(history.Current!.planningTiles.Count == 0);
            check(history.Undo()!.planningTiles.Single().color == "#FF0000");
            var original = history.Undo()!;
            check(original.planningTiles[0].x == 9999 && original.planningTiles[1].color == "#FFFFFF");
            check(history.Redo()!.planningTiles.Single().x == -2 && history.Redo()!.planningTiles.Count == 0);
        });
        test("Clearing tile history after reload preserves signed boundary cells and deterministic order", () =>
        {
            var footprint = new ImportFootprint();
            var cells = (from x in new[] { 50, -50, 49, -51 }
                         from y in new[] { -51, -50, 49, 50 } select (x, y)).ToArray();
            footprint.Record(cells.Concat(cells));
            footprint.Restore(ImportFootprint.Read(footprint.Capture()));
            foreach (var tile in new[] { (0, 0), (-1, 1), (0, 0), (99, 0) })
                footprint.ClearWorldTile(tile.Item1, tile.Item2);
            var expected = cells.Where(c => StructurePlans.TileOf(c.x, c.y) is not ((0, 0) or (-1, 1))).Order();
            check(footprint.Capture().Select(c => (c.x, c.y)).SequenceEqual(expected));
            foreach (var cell in cells) check(footprint.Contains(cell.x, cell.y) == expected.Contains(cell));
            footprint.Reset();
            check(!footprint.HasHistory);
        });
        test("Import review computes separate inclusive bounds and counts across world edges", () =>
        {
            var file = Sample();
            file.supportingTerrain.Add(new() { prefabName = "ground", x = -50, y = 49 });
            file.supportingTerrain.Add(new() { prefabName = "ground", x = -51, y = -50 });
            file.supportingTerrain.Add(new() { prefabName = "ground", x = -75, y = 21 });
            var report = new StructureReview();
            report.Add("test.json", file, _ => true);
            report.Finish();
            check(report.Cells.Count == 5 && report.Destinations.Count == 2);
            check(report.Lines[1] == "  World (-1, 0): 2 cells, X -75…-51, Y -50…21");
            check(report.Lines[2] == "  World (0, 0): 3 cells, X -50…11, Y -2…49");
        });
        test("Item word counting accepts repeated whitespace without creating blank words", () =>
        {
            check(ItemCustomizationRules.WordCount("  one\t two\r\n\nthree\u00a0four  ") == 4);
            check(ItemCustomizationRules.WordCount(" \t\n") == 0);
        });
        test("Review counts stacked layers only once per pair and excludes plans", () =>
        {
            var report = new StructureReview();
            int checks = 0;
            for (int i = 0; i < 3; i++)
                report.Add(i + ".json", Sample(), id => { checks++; return id == "ground"; });
            report.Finish();
            check(checks == 2 && report.Objects == 3 && report.Terrain == 3 && report.Cells.Count == 2);
            check(report.Conflicts.SequenceEqual(new[] { (0, 1, 2), (0, 2, 2), (1, 2, 2) }));
            check(report.Destinations.Count == 1 && report.Missing["missing"].Count == 3 &&
                report.Missing["missing"].All(p => p == (10, -2)));
        });

        test("Tracked history isolates nested edits, shares unchanged records and safely branches", () =>
        {
            var file = Sample();
            var history = new EditorDocumentHistory();
            history.Reset(file);
            var first = history.Current!;
            file.objects[0].components[0].dataBase64 = "Qg==";
            history.Record(file, new() { file.objects[0] });
            var second = history.Current!;
            check(ReferenceEquals(first.supportingTerrain[0], second.supportingTerrain[0]));
            check(!ReferenceEquals(first.objects[0], second.objects[0]) && first.objects[0].components[0].dataBase64 == "QQ==");
            file.objects.Clear();
            history.Record(file);
            check(history.Current!.objects.Count == 0 && ReferenceEquals(history.Undo(), second));
            file = EditorDocumentCopy.Clone(second);
            file.objects[0].x++;
            history.Record(file, new() { file.objects[0] });
            check(!history.CanRedo && history.Current!.objects[0].x == 11 && second.objects[0].x == 10);
            for (int i = 0; i < 40; i++)
            {
                file.objects[0].x++;
                history.Record(file, new() { file.objects[0] });
            }
            int count = 0;
            while (history.Undo() != null) count++;
            check(count == 31 && first.objects[0].x == 10);
        });

        test("Recovery round trips frozen DTOs, replaces an older draft and cannot revive after retirement", () =>
        {
            var folder = Directory.CreateTempSubdirectory("structure-draft-");
            var draft = new EditorRecovery(Path.Combine(folder.FullName, "copy.draft"));
            try
            {
                var file = Sample();
                draft.WriteAsync(file).GetAwaiter().GetResult();
                file.objects[0].signMessage = "Edited\n✓";
                draft.WriteAsync(file).GetAwaiter().GetResult();
                var recovered = EditorRecovery.Read(draft.Path);
                check(recovered.objects.Single().signMessage == "Edited\n✓" && recovered.objects.Single().components.Single().dataBase64 == "QQ==");
                check(recovered.planningTiles.Single().x == 9999 && recovered.occupiedPositions.Count == 0 &&
                    folder.GetFiles("*.json").Length == 0);
                var pending = draft.WriteAsync(file);
                draft.Retire();
                pending.GetAwaiter().GetResult();
                check(folder.GetFiles().Length == 0);
            }
            finally { draft.Retire(); folder.Delete(); }
        });

        test("Incremental draws move across chunks, retain depth order and remove oversized hits", () =>
        {
            var index = new PreviewSpatialIndex { Order = Comparer<int>.Create((a, b) => b.CompareTo(a)) };
            var hits = new List<int>();
            var box = new PreviewBounds(-10, -10, 10, 10);
            index.Add(0, box);
            index.Add(1, new PreviewBounds(-400, -400, 400, 400));
            index.Add(2, box);
            index.Query(box, hits);
            check(hits.SequenceEqual(new[] { 2, 1, 0 }));
            index.Remove(1); index.Remove(0); index.Remove(0);
            index.Add(0, new PreviewBounds(20, 20, 22, 22));
            index.Query(box, hits);
            check(hits.SequenceEqual(new[] { 2 }));
            index.Query(new PreviewBounds(21, 21, 21, 21), hits);
            check(hits.SequenceEqual(new[] { 0 }));
        });
    }
}
