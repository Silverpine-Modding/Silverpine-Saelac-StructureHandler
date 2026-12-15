# Structure Handler 1.2.45

Created by **Saelac and ChatGPT**.

This update reduces work while painting, transferring structures and processing
midnight regeneration. It also prevents stale dungeon settings from carrying
over to a new dungeon at the same coordinates.

## Requirements and installation

- Silverpine 1.7.3 and BepInEx 5.
- **[ModdingTools 1.12.0 or newer](https://github.com/Silverpine-Modding/Silverpine-Saelac-Modding-Tools/releases)** must be installed separately. This requirement is enforced by the plugin.
- Close the game. Extract `StructureHandler-1.2.45.zip` into
  `BepInEx/plugins/StructureHandler/`, replacing the previous DLL, or replace
  that DLL with the standalone download. Do not keep a second copy elsewhere
  under `BepInEx/plugins`.
- Back up your saves and structure JSONs before updating. Keep each save's
  `.sav.moddingtools` companion alongside its `.sav` file when copying or
  restoring saves. This download does not contain or update ModdingTools.

## New in 1.2.45

- Update zone colors locally and erase planning marks in batches. Undo still
  restores the whole stroke, including layered floors and bath water.
- Recheck placement, collision and roof metadata when a missing prefab preview
  recovers. Avoid unnecessary rotation math for unrotated sprites.
- Share footprint calculations between the editor and exporter, skip redundant
  terrain scans, and check live positions before acting on turf registrations.
- Clean up successfully regenerated tiles together at midnight. Remove stale
  permissions and queued imports when Silverpine removes a temporary dungeon,
  not when a player simply leaves it.
- Check that a resource marker still resolves to an eligible herb or ore
  before respawning it. Structure and save file formats are unchanged.

## Changes in 1.2.44

- Keep brush paths continuous across layout passes and erase each drag
  segment in one pass, respecting the selected layer.
- Retry missing item previews after a refresh. Avoid redrawing the map for
  text-only edits and keep preview work local for sprite and Z changes.
- Reuse one snapshot per original object during import. Calculate review
  bounds in one pass and limit terrain repair checks to duplicate candidates.
- Clear import history by world tile and skip unnecessary scenery refreshes.
  If restoration fails, roll back partial appearance overrides too.
- Let a new scene schedule its own queue work and reject stale boundary
  choices. This version does not change the structure or save file format.

## Changes in 1.2.43

- Review destination tiles, coordinate ranges, counts, missing prefabs and
  pairwise overlaps. Retry or cancel queued sections without editing save data.
- Keep Load available but prevent saving or deleting saves after an incomplete
  rollback. Block world edits when Structure Handler data was rejected.
- Recover unsaved editor work, paint continuous strokes and erase by layer.
- Share unchanged undo records, update individual preview entries and build
  large previews in stages. Saving still checks the full document.
- Reuse one scene index per import batch, refresh tracked appearances at save
  time and check for duplicate grass before running detailed diagnostics.

## Changes in 1.2.42

- Coordinate fields retain fractional offsets. Move targets refresh after a
  nudge, and grid moves shift objects and terrain by the same exact tile count.
- Repainting named terrain with an empty zone clears its old saved name.
  Previous and Next now start at opposite ends of the sprite list from Default.
- The editor handles missing component lists, rejects broken component entries
  before opening the file, and lets you retry or delete an unreadable item.
- Export bounds and unfinished coordinate selections no longer cross saves.
  A pending export cannot overwrite a file changed since the prompt appeared.
- Conflict prompts identify the two files by filename. Manual imports stop
  before changing the world if an older, unresolved local import covers the
  same cells. Resolve that queued import first, then retry.

## Changes in 1.2.41

- **Move entire structure** moves objects and supporting terrain, not planning
  marks. Marks no longer force an integer displacement or reject a move near
  a coordinate limit. The usual placement rules still apply to the building.
- The two-release cleanup for old grass zone names is now inactive as scheduled.
  The permanent fix that prevents grass from carrying a zone name to a new
  coordinate remains active.

## Changes in 1.2.40

- Select a door in the Objects tab to edit its public approach side. Each
  choice names the tile relative to the door: north/up (+Y), south/down (−Y),
  west/left (−X), or east/right (+X). Both exported and quick-placed doors
  use the game's native saved field. Locks, keys and owners are unchanged.

## Changes in 1.2.39

- Grass and swamp grass reset their zone before reuse. A native saved name is
  applied afterward, at its actual coordinate. Repeated pool callbacks cannot
  unregister another zone that replaced the grass.
- Old saves with recorded import coordinates are checked automatically. The
  repair indexes old grass records, then rechecks the exact cell, prefab and
  name before clearing a match as that world tile loads. Unrelated names,
  import cells, known persistence areas and ambiguous layers are left alone.
  Save normally; nothing is automatically saved over the original slot.
- The historical repair is enabled only for 1.2.39–1.2.40. The pool fix is
  permanent. At 1.2.41 the migration implementation can be removed; retain
  the pass-through v5 save upgrade for older companions.

## Changes in 1.2.38

- Rejected terrain repaints, moves, rotations and prefab changes leave the original record
  intact. Invalid brush Z values no longer silently place at zero. Repainting unchanged
  terrain does not mark it edited.
- Press Enter to apply a selected prefab name. Manual placement and prefab changes
  check availability and native save compatibility. Replacement rechecks saved component
  bindings and uses the new prefab's footprint instead of the old one.
- Placement now uses the final position of child colliders and submerged-tile tags,
  and reads each native collider's own saved passability flag.
  A sprite-only rotation no longer rotates a fixed box footprint; child boxes use
  their actual offset, scale and orientation. Oversized generated footprints are
  refused instead of enumerating an unbounded area.
- Individual multi-cell objects must fit on one world tile on placement, move and
  save, as already required by import. Existing JSONs are not automatically rewritten.

## Changes in 1.2.37

- Saving an open JSON now detects external edits and deletions, including
  same-size edits with unchanged timestamps. Overwrite confirmation is checked
  again before writing; **Keep editing** leaves both versions intact.
- Save and Save As no longer create a header-only undo step or discard redo
  history. Failing to combine unreadable files no longer clears the item draft.
- Switching documents or closing the editor disarms Quick Delete and placement
  brushes. Drags that started outside the preview cannot paint or erase; releasing
  outside the preview or losing focus ends the stroke.

## Changes in 1.2.36

- Validate native save IDs before replacing terrain or writing an export. An
  object that would disappear or load as another prefab is rejected; an import
  whose custom callback leaves the new object inactive rolls back.
- Preserve numbered asset names when they belong to real templates, not just
  scene copies. Fallback lookup ignores child objects and ambiguous root names.
  Missing editor metadata can be retried when a mod registers its prefab later.
- Honor registered aliases when matching scenery, resource markers, and furniture
  overrides. If two distinct saved IDs collapse onto one record, keep the original
  companion rather than guessing which data should win.
- Match component data to its declared assembly. Unambiguous legacy names still
  work; duplicate records keep the last value without running a component's load
  callback twice. Editing a native field leaves same-named components from other mods alone.
- Protect characters, their child objects, and persistent systems from terrain
  replacement, including vegetation clearing. Empty cells in bounded exports no
  longer allocate temporary turf lists.

## New in 1.2.35

- Validate the companion's flags, resources, appearances, queued record ownership
  and scenery before publishing them. A malformed record no longer partly applies a save.
  Imports and tile-flag edits are refused when Structure Handler rejects the payload.
- Record moved furniture overrides before native tile unload. Save switching and
  pool release remove the plugin's temporary sprites and extenders; stale callbacks
  cannot delete a replacement object's override.
- A failed import no longer records untouched originals for a future save switch.
  A successful rollback rebinds appearance records and the shared market board.
- A recoverable queued import failure keeps the queue in order without skipping
  existing-tile maintenance. If rollback itself fails, imports and duplicate-terrain
  repairs stop until you reload. Reload your last good save without saving the damaged session.
- Choosing “Decide on a later visit” on an old boundary import no longer asks
  again at midnight while you're still on the same world tile.
  Import overwrite decisions from a previous save cannot apply in the newly loaded save.

## New in 1.2.34

- New queued sections remember which import they came from. If older same-name
  sections converge on the same world tile and their origin cannot be proven,
  choose whether to import them together or in order. Deferring keeps both.
- A blueprint may still span world tiles. If one object's occupied cells cross
  the boundary, import now identifies the object before editing either tile.
  A failed local import no longer queues that blueprint's distant sections.
- Invalid coordinates and out-of-range footprint cells are rejected before
  they can produce an unreadable save. Failed editor writes keep the current
  document and its unsaved edits; a new file never overwrites a concurrent creation.
- Swapping the positions of tracked scenery or furniture no longer loses a
  supplemental record or appearance override on save.
- Removing a furniture range override also removes the interaction component
  created for it, without removing components supplied by a prefab or another mod.
- A missing rotation sprite falls back to the anchor cell instead of throwing
  during footprint lookup. Missing prefabs and sprite entries are retried.

## New in 1.2.33

- Use the rounded turf cell for ownership of fractional placements and correct
  older queued sections on load. Existing live furniture is not repositioned.
- Never restore a previous save's generated wilderness scenery on a save switch.
  Regeneration also discards any remembered original for that world tile.
- Refuse imports with an explicit footprint missing its anchor. Open and save
  that JSON in the editor to add the anchor. Bounded exports report crossing
  objects before writing or overwriting a file.
- Capture the original shed at scene initialization, not on opening the menu;
  later additions no longer become part of the exclusion.
- Duplicate grass repair now treats Terrain Construction snowy layers as mixed
  terrain and leaves those cells untouched.
- Combining exports compares the entire saved record, preserves intentional
  stacks, and flags exclusive-slot conflicts rather than losing either edit.

## New in 1.2.32

- Skip the second removal of an already-unregistered, inactive pooled object.
  A replacement at the same coordinate is left alone, and a reused grass or
  tree instance still unregisters normally. No save repair or reimport is needed.
- Register only active prefab branches when restoring imports or regrowing
  resources. Clean up newly created inactive clones if restoration fails.
- A lighting refresh failure after a successful import no longer leaves it
  queued for replay. If a queued structure fails validation, it and subsequent
  entries keep their order without blocking maintenance of the existing tile.

## New in 1.2.31

- Store custom Kitsune statue inscriptions, including deliberately blank text,
  with each statue's native record. Rotation and ownership are unchanged, and
  no separate save-data entry or second statue is needed.
- Existing structure JSONs still work. Reimport the edited JSON once if an older
  save has already lost the inscription; this will replace the imported area as
  usual. Unedited statues keep their prefab's default text.

## New in 1.2.30

- Toggle **Roof Overlay** in the preview toolbar to distinguish roofed, outdoor
  and unknown cells. Hover for a text readout. Coverage uses native roof tags
  at their actual positions, including Terrain Construction roof children and
  saved de-roofed floors. No structure file, save or game tile is modified.

## New in 1.2.29

- Do not remove the floor beneath overgrowth or the props standing on it.
  Grass, swamp-grass and resin edges are decorations; slippery ice is an
  overlay. Opaque ground, including overgrown rock, still replaces the floor.
- Use the same terrain classification in the editor and importer for native
  tiles and Terrain Construction variants. Repeated imports replace standalone
  decoration instances rather than accumulating them.
- Preserve independently imported edging on bounded export. Exclude decorations
  when capturing the ground to restore on floor deconstruction; activate
  registered mod ground according to its registration when restoring it.
- No structure JSON or save migration is required. This prevents new holes;
  it cannot infer the original terrain in a previously saved void.

## New in 1.2.28

- Report missing registrations and unreadable sprites with the prefab name and
  reason in Preview issues > Details; outline missing art in magenta.
- Retry failed prefab previews automatically with bounded work and backoff;
  provide Refresh Previews for manually rebuilding asset caches and Quick Place.
- Use consistent renderer discovery for catalog and preview. Active children of
  inactive prefab templates are visible; intentionally inactive alternatives are
  not drawn. A broken part cannot abort the rest of the document preview.
- Stop classifying ordinary lighting-material names as effect overlays. Keep
  FakeAO suppression and native alpha, including translucent bath water.
- Fall back to the base sprite for missing, unreadable or FakeAO sprite variants,
  with a warning and no changes to persisted variant indices.
- No JSON, save, import, game-asset or companion-plugin changes. This cannot
  supply assets from a missing/failed mod; diagnostics now explain that condition.
- Validation: clean Release build, 236 regression tests, 64 headless input/
  selection checks and compiled wiring checks. The affected installation still
  needs a live Unity visual retest; its original failure could not be reproduced
  from a log because that log was unavailable.

## Retained from 1.2.27

- Align preview clicks and orange object highlights with the active sprite's
  actual pivot, scale and orientation. Fix offset selections for all three rugs
  and the oversized Kitsune statue selection, including its different facings.
- Use cached, spatially indexed visual bounds instead of rounded import cells.
  Unused sprite variants no longer enlarge the preview's marker bounds.
- Cycle overlapping art from front to back, counting each multipart object once.
  Keep water/floors selectable and a cell-based fallback for missing/invisible art.
- Green Tiles remains an occupancy overlay. No changes to imports, placement
  rules, saved coordinates, JSON format or companion plugins are required.
- Validation: clean Release build, 229 regression tests, 64 headless input/
  selection checks and compiled wiring checks. Live Unity visual testing remains
  necessary to confirm the appearance on screen.

## Retained from 1.2.26

- Fix stranded mouse capture after text-selection drags. Release it on mouse-up
  even outside/missing fields, and recover missed releases before the next click.
- Preserve text selection, scroll and drag ownership when virtualized controls
  change a text field's ID; allocate its ID independently of the layout rectangle.
- Clicking away unfocuses the field without eating the target click. Dragging
  across the preview cannot paint/pan it, and cleanup leaves other controls alone.
- Enter-only coordinate edits and the full-field selection fixes are retained.
  No save, JSON, ModdingTools or Vertical Layers update is needed.

## Retained from 1.2.25

- Fix coordinate submission to use the field's actual keyboard-focus ID and
  intercept Enter/keypad Enter before Unity's text control handles the key.
  The previous pre-draw focus-name lookup could leave the draft unapplied.
- Preserve Enter-only edits, Escape cancellation, full-field text selection,
  placement validation and native snapping. Report unchanged/snapped moves.
- No JSON migration, save repair or companion-plugin update is needed.

## Retained from 1.2.24

- Use namespaced text-control IDs for coordinates, prefab names and other
  single-line fields. Ctrl+A and double-click select the entire value rather
  than a decimal/underscore-separated segment.
- Keep native drag/keyboard/clipboard editing and stop the preview from taking
  over text drags. Long prefab names scroll within the field. Enter-to-apply
  coordinate behavior is unchanged; no other plugin update is needed.

## Retained from 1.2.23

- Cache the composed editor preview as one resolution-scaled image on unchanged
  frames. Invalidate it for edits, selection, overlays, floor changes and pan/zoom;
  preserve native sprite sorting, transparency, rotation and viewport clipping.
  Release GPU resources on close and retain direct rendering as a fallback.
- Spread loose-item/model previews across frames with a 2 ms target and a maximum
  of four jobs per frame. Individual native renders cannot be interrupted.
- Apply selected object, terrain and item coordinate text edits only on Enter
  or keypad Enter; Escape cancels the active draft. Nudge buttons remain immediate.
- Pair with optional Vertical Layers 0.4.10 to reuse the floor-filtered document
  between GUI events while saving/undoing the complete physical document.
- No JSON migration, save repair or ModdingTools update is necessary.

## Retained from 1.2.22

- Optimize the editor's steady-state rendering with cached sprite geometry/UVs,
  visibility indexes that include sprite overhangs, and an axis-aligned draw
  fast path. Preserve native sprite-part sorting, water transparency and rotation.
- Index placement candidates by occupied and native child-collider cells;
  incrementally update the index for painting, movement and quick deletion.
- Replace JSON undo snapshots with isolated in-memory copies and coalesce text
  entry. Preserve every model field, component payload, stroke undo and the
  existing history limits; normal JSON saving is unchanged.
- Avoid visual rebuilds for zone, sign and planning changes. Cache visible
  overlays, item previews/model checks, prefab metadata and sign text layout.
  Virtualize the structure file list as well as the existing object/catalog lists.
- Prune deleted item records and release preview caches on framework-forced
  close as well as normal close. No ModdingTools update or save repair needed.

## Retained from 1.2.21

- Support multiple functioning market crates without duplicate `market` keys.
  Share exactly one board across all crates, sell their independent stock using
  that board, then change prices once per native market cycle. Keep native mail,
  sale chances and the midnight/7 AM schedule.
- Persist shared prices and the cycle stamp per save; unloaded crates cannot
  overwrite the current board with stale prices when revisited. Stock remains
  native-saved. No new remote/off-tile sales simulation is added.
- Preserve the board when another crate is destroyed or unloaded, and promote
  a remaining crate if the registered one disappears.
- Fix missing roofed greenhouse grass from Terrain Construction: direct imports
  now activate registered mod-prefab clones according to their registration
  settings before restoring component data. This covers terrain and objects,
  including rollback, without activating templates or disabled child objects.
- Reimport affected JSONs after updating to restore previously missing terrain.
  No JSON edits or ModdingTools update required. Correct the displayed plugin version.

## Retained from 1.2.20

- Add **Left / Right / Up / Down** nudge buttons beneath selected items' X/Y
  coordinates. Items and Objects share the editable distance (default 0.25),
  placement-rule toggle and undoable movement path.
- Nudging does not rewrite item payloads or commit pending customization edits.
  Save the JSON to keep the new position; no ModdingTools update is required.

## Retained from 1.2.19

- Add **Ignore Placement Rules** above the editor preview. When enabled, object
  placement, movement and fractional nudges bypass native snapping, collider,
  wall-placement and submerged-terrain restrictions. Quick Place and Items
  furniture use the exact clicked point. Default Off; resets on editor close.
- Keep one ground/floor, one wall/door/window and one water overlay per cell.
  Terrain remains grid-aligned. Existing positions are not moved when disabling
  the override, and item customization/data validation remain enabled.
- Fix false item/inventory `stored but never retrieved` messages with an
  editor-local native-envelope reader. Preserve all native field types and
  untouched fields; reject malformed/unknown data. Actual item-component reads
  and gameplay error reporting remain unchanged.
- No ModdingTools update, JSON migration or save-data rewrite is required.

## Retained from 1.2.18

- Correct the water toggle to **Export Other Water Tiles**. It filters non-bath
  water only while collecting a world export, including water beneath objects
  and inside custom bounds. Bathhouse water remains eligible regardless.
- Import every water record in the JSON, including queued imports, without
  skipping its validation, footprint or destination-ground replacement.
- Migrate the old toggle's On/Off value to the new export setting and remove its
  obsolete import key. Fresh installations default the export option to Off.
- Keep editor saves and existing JSONs intact. Previously skipped water requires
  reimporting its source JSON; no automatic world/save repair is attempted.
- Add **Show Zone Colors** beside the zone-paint controls in Quick Place/Terrain.
  Toggle named floor/terrain tints independently of other overlays, without
  modifying zone data. Colors are stable and preview work is revision-cached.

## Retained from 1.2.17

- Treat shallow water and shallow swamp water as translucent overlays alongside
  bathhouse water, allowing one floor/ground tile beneath them.
- Preserve floors and zone names when painting water; preserve water when
  painting floors. Different overlay types replace/conflict with one another
  instead of stacking into multiple water layers.
- Keep destination ground when an imported overlay has no explicit floor.
  Explicit floors replace the destination ground without adding a second floor,
  including queued imports and legacy tile records.
- Keep native transparency, bath effects and ordinary/deep-water ground-slot
  behavior. Version 1.2.18 moves the water toggle to export only.

## Retained from 1.2.16

- Add an **Items** tab with searchable native/registered item templates, unsnapped
  click-to-place copies, native 3D rotation, selection, movement and deletion.
- Furniture-items use their encoded furniture prefab and native spatial rules.
- Customize names/descriptions, full Normal–Legendary quality, eligible
  enchantments, letters and gold. Enforce the game's LLM text grammars and limits:
  30-word descriptions, 150-word letters and 0–999 gold, without truncating old data.
- Save item state in native inventory/world-item components. No new companion
  item data is needed; quality-only custom components require Structure Handler.
- Render actual item previews; preserve item data through native saves and
  pickup. Empty raw `prefab_item` placement is replaced by the populated Items tab.

## Retained from 1.2.15

- Match native sprite layering globally, including Y-sort/rotation offsets,
  Z depth, prefab pivots and transformed multipart sprites. FakeAO stays hidden.
- Enforce one ground/floor and one wall/door/window per cell. Painting replaces
  its slot with Undo; moving and duplicating cannot create occupied-slot stacks.
- Keep bathhouse water as a distinct overlay, allowing a floor beneath it and
  preserving the normal bath-water import behavior and sanity-regeneration data.
- Use native spatial placement metadata for blockers, water, snapping and
  wall-compatible furniture without requiring a live player in the editor.
- Report pre-existing or merged JSON slot conflicts instead of silently deleting
  records. Block conflicted saves and immediate/deferred imports until corrected.

## Retained from 1.2.14

- Add a **Turf collision** toggle to selected furniture in the editor's Objects
  tab. On blocks movement; Off makes that furniture passable. Save/import to apply.
- Store the setting in the existing native TurfCollider payload, so native saves
  and pickup/replacement retain it without new companion save data or runtime hooks.
- Preserve all other component data. Unsupported or malformed collider layouts
  are marked unavailable rather than adding/removing native components.

## Retained from 1.2.13

- Hide native FakeAO shadow overlays in the structure editor, including water
  edge variants, renamed renderers using FakeAO sprites and nested containers.
- Keep normal multipart door/window/furniture sprites. No prefab renderers or
  materials are modified, and in-game lighting and saved data are unchanged.
- Keep sprite-variant indices intact; a FakeAO variant is skipped only in the
  preview. No save migration, re-import or ModdingTools update is required.

## Retained from 1.2.12

- Refreshes supplemental terrain restoration and duplicate-terrain repair,
  including restored terrain after a rollback.
- Imports now use the ModdingTools tile-refresh API to rebuild native grass
  edging and water-edge shading on imported cells and their immediate neighbors.
  Neighboring terrain is not replaced or added to the import footprint.
- Refreshes are batched and deferred until native tile initialization settles.
  Queued imports refresh when applied at their destination, not when queued.
- Failed imports also refresh after rollback. A visual-service failure is
  reported in Framework Status without re-queuing a successful import.
- Requires ModdingTools 1.12.0. No save migration or automatic re-import is added.
  Earlier notes below retain the dependency requirements of their original releases.

## Retained from 1.2.11

- Player-buildable world tiles permit the normal **Pick Up Furniture** action on
  pickup-capable furniture, including objects retaining the native owned flag.
  The tile toggle is labeled **Build / Sleep / Pickup**.
- The pickup highlight and click permission both use the furniture's location.
  Pickup distance, inventory capacity, contents, and native item creation and
  placement are unchanged; no pickup components are added to other objects.
- Existing marked tiles work immediately. Disabling the flag restores normal
  restrictions for furniture still in place without erasing ownership data.
  No save migration, re-import or ModdingTools update is required.

## Retained from 1.2.10

- Marking a world tile player buildable also grants player bed-sleeping permission
  there, including wilderness and NPC-owned imported beds. This continues using
  the existing per-save flag, now labeled **Build / Sleep / Pickup**.
- Permission is evaluated at the bed's coordinates. Turning the flag off restores
  normal ownership checks without changing the bed's saved owner, NPC routines,
  relationship values, or rental hours.
- Roof and cold restrictions remain intact; ground sleeping is unchanged.
  No save migration or ModdingTools update is required.

## Retained from 1.2.9

- **Paint Zones** in the editor's Terrain tab and Quick Place's Terrain/Structural
  categories renames existing terrain/floor zones with left-click and drag.
- Uses the Zone text field without replacing tiles or changing their appearance.
  Empty cells and non-terrain objects are untouched. Blank names clear a zone name.
- Fast drags fill skipped cells; right-click cancels and middle-drag pans. A whole
  stroke is one Undo action. Changes are saved in the structure JSON for import.
- No save-format migration or ModdingTools update is needed.

## Retained from 1.2.8

- Fix false "ambiguous" results for duplicate grass beside terrain with native
  seasonal overgrowth. Only edging actually owned by the native grass component,
  with the expected visual-only component set and child hierarchy, is accepted.
  Independently placed edging and unknown/mod-added children remain protected.
- Verified edging no longer counts as a separate terrain layer. The game's
  normal release cleanup removes only an excess grass copy's owned edging.
- The repair dialog and coordinate report now explain why any cells are skipped.
  Backups and confirmation remain required. No save is automatically repaired,
  and no ModdingTools update is needed.

## Retained from 1.2.7

- **Prevent neighboring grass duplication on save/load:** exclude unused,
  inactive reuse-pool entries from native saves regardless of stale coordinates.
  The filter no longer relies on an import footprint or instance-discard markers.
  It does not delete live surroundings, intentionally inactive non-pool content,
  or change import replacement bounds.
- **Repair Duplicate Terrain:** new in-game Structure Handler action previews
  the number of redundant grass copies and affected loaded cells, then asks for
  confirmation. It keeps one existing plain grass tile per safe cell. Mixed
  terrain layers, named zones, nonstandard depth, and modified/unknown state are
  skipped; furniture, vegetation, trees, and other terrain types are not removed.
- Existing saves receive a read-only detection notice, not automatic deletion.
  Repair requires a normal save and a successful disk backup plus fresh checkpoint
  (including unsaved progress). Backups and coordinate reports are kept in
  `Saves/StructureHandler Repair Backups/`, with restoration instructions.
- Save normally after repair to retain the correction. No original save is
  overwritten by the repair action. No ModdingTools update is required.

## Retained from 1.2.6

- **Ground underneath editor objects:** imports carry over the destination's
  actual terrain wherever the JSON supplies no replacement terrain. This fixes
  standalone wells and the same issue for other furniture, walls/doors,
  crops, herbs, and ores, including multi-cell footprints. Trees and obstructing
  objects are still cleared; explicit imported terrain takes precedence.
- Carried terrain retains its room name, appearance, component state, and
  existing floor-deconstruction history. It follows the import's rollback and
  native/supplemental save paths. Queued imports capture it when the destination
  is loaded; portable JSONs are not rewritten with destination terrain.
- **Well reimport stacking:** replacement now recognizes matching incoming
  prefabs and previously imported supplemental objects even without native
  serialization. Character and persistent-object exclusions remain in place.

## Earlier fixes retained

- Save registrations and gameplay hooks survive destruction of Silverpine's
  initial plugin host during bootstrap.
- Terrain and scenery not covered by native serialization receive per-save
  supplemental records. Cleared nonserialized originals are tracked so they
  do not return over imported structures. Live edits and removals update these
  records instead of replaying historical exports.
- Unused pooled trees/grass are filtered out of native saves, now without a
  coordinate restriction. Active objects are not blacklisted. Exact imported-cell footprints persist
  per save and are cleared when their world tile is intentionally regenerated.
- Global tile-protection/buildability configuration is no longer copied into
  unrelated saves. Existing per-save choices remain intact.
- Ordinary sprite variation is stored in native component state where supported.
  Native seasonal variation and rotation retain their native saving behavior.
  Explicit fixed-sprite choices and unsupported component overrides retain
  companion support; prefab-default interaction extenders need no extra record.
- Imported floors capture their destination's underlying ground for later
  deconstruction. Replacing an existing floor inherits its original ground,
  not the previous floor. New exports omit source-specific ground history.
  Fresh ground restored by deconstruction remains saveable, including plain dirt.

## Important upgrade notes

- This update does not automatically reimport structures or guess which active
  trees are unwanted. Use **Repair Duplicate Terrain** for redundant plain grass
  ground. If a cell is skipped as ambiguous, inspect it manually; do not assume
  all stacked objects are redundant. Repair is limited to currently loaded areas.
- Already-missing ground cannot be recovered from an empty destination. Use a
  save from before the damaged import, or add the intended supporting terrain
  in the editor before reimporting.
- Existing floors are not retroactively assigned different underlying terrain
  merely by loading the save. If a newly imported floor's restorable destination
  ground cannot be identified, that import section stops before replacement
  instead of inventing default grass.
- No saves or structure JSONs are rewritten merely by installing the update.

## Verification and contents

- Release build: zero warnings and errors.
- **219 Unity-independent regression tests**, **57 headless editor-input checks**,
  **38 native serialization/permission checks**, **56 Unity-Mono checks**, and
  the compiled hook/lifecycle checks pass.
- The optional Vertical Layers 0.4.10 companion is published separately for
  floor-view caching and complete-document save/undo support.
- Real gameplay, rendering, mouse interaction and complete save/load behavior
  still need in-game verification; automated checks do not substitute for it.
- Downloads contain only the plugin and documentation, without proprietary
  game assemblies, dependencies, configuration, save data, or debug symbols.

See the included README for detailed behavior, backup restoration, and build instructions.
