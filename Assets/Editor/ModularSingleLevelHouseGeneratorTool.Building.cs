#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.BuildingSystem;
using Zombera.Data;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly List<Mesh> _bakedMeshes = new();
        private static readonly List<Material> _bakedMaterials = new();

        /// <summary>Where the breakable-window tuning asset lives. Created by its own menu entry.</summary>
        private const string BreakableWindowSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/BreakableWindowSettings.asset";

        private static BreakableWindowSettings s_breakableWindowSettings;

        /// <summary>Returns a human-readable folder name for a floor level (0 = "Ground Floor", 1 = "1st Floor", etc.).</summary>
        private static string LevelFolderName(int level)
        {
            return level switch
            {
                0 => "Ground Floor",
                1 => "1st Floor",
                2 => "2nd Floor",
                3 => "3rd Floor",
                _ => $"{level}th Floor"
            };
        }

        private static string BuildHierarchyAndSavePrefab(GenerationContext context)
        {
            if (context.Settings != null && context.Settings.LayoutPlan != null)
                return BuildLayoutHierarchyAndSavePrefab(context);

            var root = new GameObject(context.AssetFileName);
            var floorsParent = new GameObject("Floors");
            var ceilingsParent = new GameObject("Ceilings");
            var wallsParent = new GameObject("Walls");
            var stairsParent = new GameObject("Stairs");
            var roofParent = new GameObject("Roof");

            // ── Sub-parents ──────────────────────────────────────────
            // Floor level sub-groups
            var floorLevelParents = new Transform[context.Plan.FloorCount];
            var ceilingLevelParents = new Transform[context.Plan.FloorCount];
            for (var level = 0; level < context.Plan.FloorCount; level++)
            {
                var floorLabel = LevelFolderName(level);
                var floorLevel = new GameObject(floorLabel);
                floorLevel.transform.SetParent(floorsParent.transform, false);
                floorLevelParents[level] = floorLevel.transform;

                var ceilingLevel = new GameObject(floorLabel);
                ceilingLevel.transform.SetParent(ceilingsParent.transform, false);
                ceilingLevelParents[level] = ceilingLevel.transform;
            }

            // Wall sub-groups
            var externalWallsParent = new GameObject("External");
            externalWallsParent.transform.SetParent(wallsParent.transform, false);
            var internalWallsParent = new GameObject("Internal");
            internalWallsParent.transform.SetParent(wallsParent.transform, false);

            floorsParent.transform.SetParent(root.transform, false);
            ceilingsParent.transform.SetParent(root.transform, false);
            wallsParent.transform.SetParent(root.transform, false);
            stairsParent.transform.SetParent(root.transform, false);
            roofParent.transform.SetParent(root.transform, false);

            try
            {
                using (Step("Foundations & floors"))
                    PlaceFoundationsAndFloors(context, floorLevelParents);

                using (Step("Stairs"))
                    PlaceStairs(context, stairsParent.transform);

                using (Step("Perimeter walls"))
                    PlacePerimeterWalls(context, externalWallsParent.transform, stairsParent.transform);

                using (Step("Fuse box"))
                    PlaceFuseBox(context, externalWallsParent.transform);

                using (Step("Room content (interior walls)"))
                    PlacePlannedRoomContent(context, root.transform, internalWallsParent.transform);

                using (Step("Interior props"))
                    PlaceInteriorProps(context, root.transform);

                // Authoritative door-facing stamp — placement uses this instead of
                // guessing which StairSocket is the front door.
                using (Step("Main door anchor"))
                    StampMainDoorAnchor(root, context.Plan);

                // Ceilings always close the interior volume (with stairwell cutouts).
                // Only the exterior roof assembly, parapet, and guttering are skip-controlled.
                using (Step("Room ceilings"))
                    PlaceRoomCeilings(context, ceilingLevelParents);

                if (!context.Settings.SkipRoofAndCeiling)
                {
                    using (Step("Parapet walls"))
                        PlaceParapetWalls(context, externalWallsParent.transform);

                    // Roofs: top cap + step-back roofs at each shrink level
                    using (Step("Roofs"))
                        PlaceSkyscraperRoofs(context, roofParent.transform);

                    // Guttering and downpipes along roof eaves
                    using (Step("Guttering"))
                        PlaceGuttering(context, roofParent.transform);
                }
                else
                {
                    Debug.Log("[ModularSingleLevelHouseGeneratorTool] Skipping roof assembly, parapet & guttering (SkipRoofAndCeiling override is enabled).");
                }

                // Applied after every group exists and before the save, so the disabled state is what
                // lands in the prefab. Deliberately not done while building: several placement passes read
                // the hierarchy they have just written.
                ApplyInteriorGroupVisibility(context, root, ceilingsParent, roofParent);

                // The record goes on the root before the single save, so a regenerated prefab carries the seed
                // it was actually built with even when that seed was rolled from the clock.
                using (Step("Generation record"))
                    StampGenerationRecord(root, context);

                using (Step("Save prefab"))
                {
                    // THE SKIN GOES ON BEFORE THE FIRST WRITE. It used to run after the save, on the loaded
                    // asset, which meant writing the whole hierarchy, reading it back and writing it again —
                    // 1095 ms of serialisation around 21 ms of material changes.
                    using (Step("Skin materials"))
                        ApplySkinFromTable(context, root);

                    // THE ASSET IS CREATED EMPTY FIRST, SO THE FULL WRITE HAPPENS ONCE.
                    //
                    // The build needs the baked meshes and materials to be SUB-ASSETS of the prefab, and
                    // AddObjectToAsset cannot target an asset that does not exist yet. The obvious order —
                    // write the building, add the sub-assets, write it again — therefore pays for TWO full
                    // serialisations of the hierarchy, and removing the second was measured to leave every
                    // RoomVis MeshFilter NULL: SaveAssetIfDirty does not write references to objects added
                    // after the write it follows.
                    //
                    // Creating the asset from an empty root makes the sub-assets available BEFORE the only write
                    // that matters, so the references are written in the same pass as the building. It is NOT
                    // free — measured 563 ms, most of it the import of the new asset — so a building with
                    // nothing to bake skips it and writes once, which is exactly what it did before.
                    var hasBaked = _bakedMeshes.Count > 0 || _bakedMaterials.Count > 0;

                    // ONE IMPORT FOR THE WHOLE SEQUENCE, NOT ONE PER WRITE.
                    //
                    // Writing the placeholder, attaching the baked meshes and materials, and writing the real
                    // prefab are four asset-database operations in a row, and each one was paying its own
                    // import: measured 514 ms for the placeholder and 754 ms for the full write, against
                    // ~380 ms of actual geometry building for the entire house. StartAssetEditing defers the
                    // imports so the sequence is imported once, when StopAssetEditing runs.
                    //
                    // EVERYTHING THAT READS AN ASSET BACK IS OUTSIDE THE BLOCK. While imports are deferred the
                    // database can still be reporting the pre-write state, so LoadAssetAtPath on the asset this
                    // block just wrote — and the Selection ping below — must happen after the flush, not in it.
                    AssetDatabase.StartAssetEditing();
                    try
                    {
                        if (hasBaked)
                            using (Step("  · create asset"))
                            {
                                var placeholder = new GameObject("__PendingPre_Save");
                                try
                                {
                                    PrefabUtility.SaveAsPrefabAsset(placeholder, context.AssetPath);
                                }
                                finally
                                {
                                    UnityEngine.Object.DestroyImmediate(placeholder);
                                }
                            }

                        using (Step("  · add baked meshes"))
                            foreach (var mesh in _bakedMeshes)
                            {
                                mesh.hideFlags = HideFlags.None;
                                AssetDatabase.AddObjectToAsset(mesh, context.AssetPath);
                            }

                        using (Step("  · add baked materials"))
                            foreach (var mat in _bakedMaterials)
                            {
                                mat.hideFlags = HideFlags.None;
                                AssetDatabase.AddObjectToAsset(mat, context.AssetPath);
                            }

                        using (Step("  · save asset"))
                            PrefabUtility.SaveAsPrefabAsset(root, context.AssetPath);
                    }
                    finally
                    {
                        using (Step("  · flush imports"))
                            AssetDatabase.StopAssetEditing();
                    }

                    using (Step("  · save asset (dirty)"))
                    {
                        var saved = AssetDatabase.LoadAssetAtPath<GameObject>(context.AssetPath);
                        if (saved != null)
                            AssetDatabase.SaveAssetIfDirty(saved);
                    }
                }

                Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(context.AssetPath);
                EditorGUIUtility.PingObject(Selection.activeObject);

                var stairNote = context.Plan.NeedsStairs
                    ? $", {context.Plan.StairTransitions.Length} stair run(s)"
                    : string.Empty;
                var ok =
                    $"Saved '{context.AssetPath}' ({context.BuildingCategory}, footprint {context.Plan.Width}x{context.Plan.Depth} cells, {context.Plan.FloorCount} floor(s){stairNote}, {CellSize}m grid / {WallHeight}m story height).";
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] {ok}");
                return context.AssetPath;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                _bakedMeshes.Clear();
                _bakedMaterials.Clear();
            }
        }

        /// <summary>
        ///     Hides the roof and ceiling groups, and separately the interior props group, when the
        ///     generator is asked to. Hidden rather than removed: every object stays in the prefab and one
        ///     tick in the Inspector restores it.
        /// </summary>
        /// <remarks>
        ///     Two independent switches, because they are wanted for different reasons — roof and ceilings
        ///     to see the interior shell, props to see the walls and room shapes without furniture. The
        ///     groups are taken as parameters where the caller already holds them, and looked up by name
        ///     otherwise, because the props container is created inside the props pass and never returned.
        /// </remarks>
        private static void ApplyInteriorGroupVisibility(GenerationContext context, GameObject root,
            GameObject ceilingsParent, GameObject roofParent)
        {
            var shellHidden = 0;
            if (context.Settings.HideInteriorRoofAndCeilingGroups)
            {
                shellHidden += HideGroup(root, "Ceilings", ceilingsParent);
                shellHidden += HideGroup(root, "Roof", roofParent);
            }

            var propsHidden = context.Settings.HideInteriorProps
                ? HideGroup(root, "InteriorProps", null)
                : 0;

            if (shellHidden == 0 && propsHidden == 0)
                return;

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Hid {shellHidden} roof/ceiling group(s) " +
                      $"and {propsHidden} props group(s) — they are still in the prefab, just switched off.");
        }

        /// <summary>Switches one group off, preferring the caller's reference over a name lookup.</summary>
        private static int HideGroup(GameObject root, string groupName, GameObject known)
        {
            var group = known != null ? known : FindChildByName(root, groupName);
            if (group == null)
                return 0;

            group.SetActive(false);
            return 1;
        }

        private static GameObject FindChildByName(GameObject root, string name)
        {
            var child = root.transform.Find(name);
            return child != null ? child.gameObject : null;
        }

        private static void PlacePerimeterWalls(GenerationContext context, Transform wallsParent, Transform stairsParent)
        {
            foreach (var levelPlan in context.Plan.PerimeterWallPlans)
            {
                // Commercial ground floors swap the storefront for shop glass.
                var glassBySegment = ResolveShopGlassSegments(context, levelPlan);

                foreach (var plannedSegment in levelPlan.Segments)
                {
                    if (plannedSegment.IsNoWall) continue; // cutout
                    glassBySegment.TryGetValue(plannedSegment.SegmentIndex, out var glassPiece);
                    PlacePerimeterWallSegment(context, wallsParent, stairsParent, levelPlan.Level, plannedSegment, glassPiece);
                }

                for (var i = 0; i < levelPlan.CutSegments.Count; i++) // cutout
                {
                    var cut = levelPlan.CutSegments[i];
                    PlacePerimeterWallSegment(context, wallsParent, stairsParent, levelPlan.Level,
                        new PlannedPerimeterSegment(cut.Segment, 1000 + i, cut.IsDoor, cut.IsWindow,
                            isVehicleDoor: cut.IsVehicleDoor, isOpenEdge: cut.IsOpenEdge), null); // large-program dispatch
                }
            }
        }

        /// <summary>
        ///     Maps ground-floor perimeter segments on the door side to shop-glass pieces
        ///     (caps at building corners, full pieces between). Commercial buildings only.
        /// </summary>
        private static Dictionary<int, GameObject> ResolveShopGlassSegments(GenerationContext context, LevelWallPlan levelPlan)
        {
            var map = new Dictionary<int, GameObject>();
            if (levelPlan.Level != 0 || context.BuildingCategory != CityDistrictType.Commercial)
                return map;
            if (context.Prefabs.ShopGlassFull == null)
                return map;

            var doorIndex = context.Plan.PrimaryDoorSegmentIndex;
            if (doorIndex < 0 || levelPlan.Segments.Count == 0)
                return map;

            var width = context.Plan.Width;
            var depth = context.Plan.Depth;
            int sideStart, sideLength;
            if (doorIndex < width) { sideStart = 0; sideLength = width; }
            else if (doorIndex < 2 * width) { sideStart = width; sideLength = width; }
            else if (doorIndex < 2 * width + depth) { sideStart = 2 * width; sideLength = depth; }
            else { sideStart = 2 * width + depth; sideLength = depth; }

            // Runs are always ordered along the side: rows run along +X, columns along +Z.
            var sideDir = sideStart < 2 * width ? Vector3.right : Vector3.forward;

            ComposeGlassRunsOnSide(context, levelPlan, sideStart, sideLength, sideDir, map);

            // Corner shops continue the storefront around one corner onto the adjacent
            // side column — the two runs meet at 90° with their cap pieces.
            if (context.Plan.CornerStorefront)
            {
                var cornerStart = context.Plan.CornerSideIsLeft ? 2 * width : 2 * width + depth;
                ComposeGlassRunsOnSide(context, levelPlan, cornerStart, depth, Vector3.forward, map);
            }

            return map;
        }

        /// <summary>
        ///     Composes shop-glass runs along one perimeter side, splitting around any
        ///     door segments so glass never replaces a doorway.
        /// </summary>
        private static void ComposeGlassRunsOnSide(
            GenerationContext context, LevelWallPlan levelPlan,
            int sideStart, int sideLength, Vector3 sideDir,
            Dictionary<int, GameObject> map)
        {
            var sideEnd = sideStart + sideLength;

            var runStart = -1;
            for (var i = sideStart; i < sideEnd; i++)
            {
                var isGlass = !levelPlan.Segments[i].IsDoor && !levelPlan.Segments[i].IsOpenEdge;
                if (isGlass && runStart < 0)
                    runStart = i;

                if (!isGlass && runStart >= 0)
                {
                    AssignShopGlassRun(context, levelPlan, runStart, i - 1, sideDir, map);
                    runStart = -1;
                }
            }

            if (runStart >= 0)
                AssignShopGlassRun(context, levelPlan, runStart, sideEnd - 1, sideDir, map);
        }

        /// <summary>
        ///     Composes a glass run: 1-wide runs get the double-capped piece, longer runs
        ///     get a cap at each end with full pieces between (e.g. left cap, fulls, right cap).
        /// </summary>
        private static void AssignShopGlassRun(
            GenerationContext context, LevelWallPlan levelPlan,
            int runStart, int runEnd, Vector3 sideDir,
            Dictionary<int, GameObject> map)
        {
            var length = runEnd - runStart + 1;

            if (length == 1)
            {
                map[runStart] = context.Prefabs.ShopGlassCapBoth ?? context.Prefabs.ShopGlassFull;
                return;
            }

            var startCap = ResolveShopGlassCap(context, levelPlan, runStart, -sideDir);
            var endCap = ResolveShopGlassCap(context, levelPlan, runEnd, sideDir);
            for (var i = runStart; i <= runEnd; i++)
            {
                if (i == runStart)
                    map[i] = startCap;
                else if (i == runEnd)
                    map[i] = endCap;
                else
                    map[i] = context.Prefabs.ShopGlassFull;
            }
        }

        private static GameObject ResolveShopGlassCap(
            GenerationContext context, LevelWallPlan levelPlan, int segmentIndex, Vector3 pillarSide)
        {
            var segment = levelPlan.Segments[segmentIndex];
            var leftWorld = segment.Segment.Rotation * Vector3.left;
            var cap = Vector3.Dot(leftWorld, pillarSide) > 0.9f
                ? context.Prefabs.ShopGlassCapLeft
                : context.Prefabs.ShopGlassCapRight;
            return cap ?? context.Prefabs.ShopGlassFull;
        }

        private static void PlacePerimeterWallSegment(
            GenerationContext context,
            Transform wallsParent,
            Transform stairsParent,
            int level,
            PlannedPerimeterSegment plannedSegment,
            GameObject glassOverride)
        {
            var isVehicleDoor = plannedSegment.IsVehicleDoor;
            var prefab = plannedSegment.IsOpenEdge
                ? context.Settings.ExteriorOpenEdgePrefab
                : isVehicleDoor
                    ? context.Settings.ExteriorVehicleDoorPrefab != null ? context.Settings.ExteriorVehicleDoorPrefab : context.Prefabs.Doorway
                    : glassOverride != null ? glassOverride : ResolvePerimeterWallPrefab(context, plannedSegment);
            if (prefab == null)
                return;

            // Doors from external packs don't include wall surround — place kit doorway behind them
            var isOverrideDoor = !isVehicleDoor && plannedSegment.IsDoor && prefab != context.Prefabs.Doorway;
            if (isOverrideDoor && context.Prefabs.Doorway != null)
            {
                var doorFrame = PrefabUtility.InstantiatePrefab(context.Prefabs.Doorway, wallsParent) as GameObject;
                if (doorFrame != null)
                {
                    doorFrame.name = $"Wall_L{level}_{plannedSegment.SegmentIndex:D2}_DoorFrame";
                    doorFrame.transform.localPosition = plannedSegment.Segment.Position;
                    doorFrame.transform.localRotation = plannedSegment.Segment.Rotation;
                    SetFrameMaterials(doorFrame, context);
                }
            }

            var go = PrefabUtility.InstantiatePrefab(prefab, wallsParent) as GameObject;
            if (go == null)
                return;

            go.name = $"Wall_L{level}_{plannedSegment.SegmentIndex:D2}_{ResolvePerimeterWallTag(plannedSegment, prefab)}";
            go.transform.localPosition = plannedSegment.Segment.Position;
            go.transform.localRotation = plannedSegment.Segment.Rotation;

            // Apply door-specific adjustments for non-kit door prefabs
            if (isOverrideDoor)
            {
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Applying door adapter to {go.name}, prefab={prefab.name}");
                ApplyDoorAdapter(go, context, isExterior: true);
            }

            if (plannedSegment.IsDoor && !isVehicleDoor)
                TryPlaceExteriorStairsForDoor(context, stairsParent, plannedSegment);

            // Shop-glass segments are their own window wall — don't nest the old
            // closed-window mesh inside them.
            if (plannedSegment.IsWindow && glassOverride == null)
                PlaceWindowClosedMesh(context, go);

            // A storefront is the wall segment itself, so it gets the breakable treatment directly.
            if (glassOverride != null)
                WireShopGlass(go);
        }

        private static void PlaceParapetWalls(GenerationContext context, Transform wallsParent)
        {
            var config = context.ActiveRoofType;
            if (config == null || config.Style != RoofStyle.Flat || config.ParapetYScale <= 0f)
                return;

            var prefs = context.Prefabs;
            if (prefs.Wall == null)
                return;

            var topLevel = context.Plan.FloorCount - 1;

            foreach (var levelPlan in context.Plan.PerimeterWallPlans)
            {
                if (levelPlan.Level != topLevel)
                    continue;

                foreach (var seg in levelPlan.Segments)
                {
                    if (seg.IsNoWall || seg.IsOpenEdge) continue; // cutout or open edge: no wall to stand on
                    PlaceParapetPiece(wallsParent, prefs.Wall, config, topLevel, seg.Segment, seg.SegmentIndex);
                }

                for (var i = 0; i < levelPlan.CutSegments.Count; i++) // cutout
                    if (!levelPlan.CutSegments[i].IsOpenEdge) // no wall under the parapet
                        PlaceParapetPiece(wallsParent, prefs.Wall, config, topLevel,
                            levelPlan.CutSegments[i].Segment, 1000 + i);
                break;
            }
        }

        private static void PlaceParapetPiece(Transform wallsParent, GameObject wallPrefab, RoofTypeConfig config,
            int topLevel, WallSegment segment, int index)
        {
            var go = PrefabUtility.InstantiatePrefab(wallPrefab, wallsParent) as GameObject;
            if (go == null) return;

            go.name = $"Parapet_L{topLevel}_{index:D2}";
            go.transform.localPosition = segment.Position + new Vector3(0f, WallHeight, 0f);
            go.transform.localRotation = segment.Rotation;
            go.transform.localScale = new Vector3(1f, config.ParapetYScale, config.ParapetZScale);
            // Push inward along the wall's forward axis
            go.transform.localPosition += go.transform.forward * config.ParapetInset;
            BakeMeshScale(go);
        }

        // ── Retrofit entry points ────────────────────────────────────────────
        //
        // The retrofit pass over already-generated buildings calls the SAME stamps the generator does, so
        // there is exactly one definition of "a wired window" and the city cannot end up with two flavours.

        /// <summary>
        ///     Stamps the breakable-window stack onto an existing window segment. Idempotent.
        ///     Returns true only when this call did the work, so the caller can report what it changed.
        /// </summary>
        internal static bool WireBreakableWindowForRetrofit(GameObject windowGo)
        {
            if (windowGo == null) return false;
            if (windowGo.GetComponent<BreakableWindow>() != null) return false;

            var pane = FindWindowPane(windowGo);
            if (pane == null) return false;

            WireBreakableWindow(windowGo, pane);
            return true;
        }

        /// <summary>Stamps the breakable storefront stack onto an existing shop-glass segment. Idempotent.</summary>
        internal static bool WireShopGlassForRetrofit(GameObject glassGo)
        {
            if (glassGo == null) return false;
            if (glassGo.GetComponent<BreakableWindow>() != null) return false;

            WireShopGlass(glassGo);
            return true;
        }

        /// <summary>
        ///     The pane inside a window segment: the child carrying the window's health pool. Falls back to a
        ///     child named like a modular window so a segment generated before panes carried health is still
        ///     found.
        /// </summary>
        private static GameObject FindWindowPane(GameObject windowGo)
        {
            foreach (var health in windowGo.GetComponentsInChildren<StructureHealth>(true))
            {
                if (health == null || health.gameObject == windowGo) continue;
                return health.gameObject;
            }

            foreach (var t in windowGo.GetComponentsInChildren<Transform>(true))
            {
                if (t.gameObject == windowGo) continue;
                if (t.name.IndexOf("Window_Modular", StringComparison.Ordinal) >= 0) return t.gameObject;
            }

            return null;
        }

        private static void PlaceWindowClosedMesh(GenerationContext context, GameObject windowGo)
        {
            if (context.Prefabs.WindowClosed == null) return;

            var closed = PrefabUtility.InstantiatePrefab(context.Prefabs.WindowClosed, windowGo.transform) as GameObject;
            if (closed == null) return;

            closed.name = context.Prefabs.WindowClosed.name;
            closed.transform.localPosition = Vector3.zero;
            closed.transform.localRotation = Quaternion.identity;

            if (context.Prefabs.WindowMoulding != null)
            {
                var moulding = PrefabUtility.InstantiatePrefab(context.Prefabs.WindowMoulding, windowGo.transform) as GameObject;
                if (moulding != null)
                {
                    moulding.name = context.Prefabs.WindowMoulding.name;
                    moulding.transform.localPosition = new Vector3(0f, 0f, -0.034f);
                    moulding.transform.localRotation = Quaternion.identity;
                }
            }

            // The pane is in place; make it breakable and make the opening enterable once it is.
            WireBreakableWindow(windowGo, closed);
        }

        /// <summary>
        ///     Shop glass is placed as the whole wall segment, so it IS the piece that has to become breakable
        ///     — there is no separate pane to swap.
        /// </summary>
        /// <remarks>
        ///     THIS ALSO FIXES A HOLE IN THE BUILDING. The <c>ShopGlass_*</c> pieces ship with NO collider:
        ///     measured on a generated <c>Commercial_4x4</c>, all three storefront segments reported
        ///     <c>solidColliders=0</c> while every plain wall segment reported 1. A storefront was therefore
        ///     walk-through. The collider added below is what makes the glass solid, and
        ///     <see cref="BreakableWindow" /> disabling it is what makes a broken one enterable — so the
        ///     ordering matters and neither half is optional.
        /// </remarks>
        private static void WireShopGlass(GameObject glassGo)
        {
            if (glassGo == null) return;
            if (glassGo.GetComponent<BreakableWindow>() != null) return;

            var settings = ResolveBreakableWindowSettings();

            // Shop glass has no pane child and no health of its own in the kit prefab, so the window's
            // health pool goes on the piece itself.
            var health = glassGo.GetComponentInChildren<StructureHealth>(true);
            if (health == null)
                health = glassGo.AddComponent<StructureHealth>();

            health.SetMaxHealth(settings.maxHealth, true);
            health.SetDestroyGameObjectOnDeath(false);

            var collider = EnsureGlassCollider(glassGo);
            var window = glassGo.AddComponent<BreakableWindow>();
            window.Configure(BuildShopGlassConfig(collider, settings));

            if (collider == null)
                Debug.LogWarning($"[ModularSingleLevelHouseGeneratorTool] Shop glass '{glassGo.name}' has no " +
                                 "mesh to collide with — the storefront will stay walk-through.");
        }

        /// <summary>
        ///     Shop glass takes the material-swap damage path, not the pane-swap one: it has no pane child and
        ///     the kit ships no hole-bearing mesh variant of a storefront piece.
        /// </summary>
        /// <remarks>
        ///     A single damaged-glass material covers both the cracked and the broken look, because the kit
        ///     ships only one (<c>M_Glass_Cracked_Light</c>). Splitting them into two distinct states needs a
        ///     shattered material or a hole-bearing mesh, neither of which exists yet — a follow-up, and the
        ///     reason the two fields on the settings asset are separate already.
        /// </remarks>
        private static BreakableWindowConfig BuildShopGlassConfig(Collider collider, BreakableWindowSettings settings)
        {
            var damageGlass = ResolveDamageGlassMaterial(settings);
            var config = BreakableWindowConfig.FromSettings(null, collider, settings);
            config.CrackedGlassMaterial = damageGlass;
            config.BrokenGlassMaterial = damageGlass;

            // Shop glass has no pane to swap, so the pane path must stay null or SwapPane would be chosen.
            config.CrackedPanePrefab = null;
            config.BrokenPanePrefab = null;
            return config;
        }

        /// <summary>Where the damaged-glass material lives, used when the settings asset leaves it empty.</summary>
        private const string DefaultDamageGlassPath =
            "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/Meshes/M_Glass_Cracked_Light.mat";

        private static Material s_damageGlassMaterial;

        /// <summary>
        ///     The damaged-glass material: whatever the settings asset configures, else the kit default.
        ///     Cached because a shopping street asks for it once per storefront segment.
        /// </summary>
        private static Material ResolveDamageGlassMaterial(BreakableWindowSettings settings)
        {
            if (settings != null && settings.brokenGlassMaterial != null) return settings.brokenGlassMaterial;
            if (s_damageGlassMaterial != null) return s_damageGlassMaterial;

            s_damageGlassMaterial = AssetDatabase.LoadAssetAtPath<Material>(DefaultDamageGlassPath);
            if (s_damageGlassMaterial == null)
                Debug.LogWarning("[ModularSingleLevelHouseGeneratorTool] No damaged-glass material at " +
                                 DefaultDamageGlassPath +
                                 " — a broken storefront will still open, but its glass will look intact.");

            return s_damageGlassMaterial;
        }

        /// <summary>
        ///     Gives a shop-glass piece the MeshCollider the kit omitted, sized by the mesh it already
        ///     renders. Idempotent.
        /// </summary>
        private static Collider EnsureGlassCollider(GameObject glassGo)
        {
            var existing = FindApertureCollider(glassGo);
            if (existing != null) return existing;

            var meshFilter = glassGo.GetComponentInChildren<MeshFilter>(true);
            if (meshFilter == null || meshFilter.sharedMesh == null) return null;

            // Collider goes on the MeshFilter's own object so it needs no transform maths, and takes its
            // exact shape from that mesh — a box would block the apertures inside the frame as well.
            // Direct sharedMesh assignment is the pattern the other kit-build tools here use
            // (RoadKitPrefabBuildTool, TunnelKitPrefabBuildTool).
            var host = meshFilter.gameObject;
            var collider = host.AddComponent<MeshCollider>();
            collider.sharedMesh = meshFilter.sharedMesh;
            collider.convex = false;
            collider.isTrigger = false;
            return collider;
        }

        /// <summary>
        ///     Installs the breakable-window stack on one window piece. Idempotent: an already-wired window is
        ///     left alone, because generation is re-runnable.
        /// </summary>
        /// <remarks>
        ///     THE COLLIDER ASSIGNMENT IS THE LOAD-BEARING LINE. The aperture on this kit is blocked by the
        ///     3.0 x 3.0 m MeshCollider on <c>SM_Window</c>, NOT by the 2.0 x 1.0 m glass pane, which has no
        ///     collider at all. A break that only swapped the pane mesh left the window solid, so the component
        ///     is handed the one collider that has to go away.
        /// </remarks>
        private static void WireBreakableWindow(GameObject windowGo, GameObject closedPane)
        {
            if (windowGo == null || closedPane == null) return;
            if (windowGo.GetComponent<BreakableWindow>() != null) return;

            var settings = ResolveBreakableWindowSettings();
            var apertureCollider = FindApertureCollider(windowGo);

            ConfigureWindowHealth(closedPane, settings);

            var window = windowGo.AddComponent<BreakableWindow>();
            window.Configure(BreakableWindowConfig.FromSettings(closedPane, apertureCollider, settings));

            if (apertureCollider == null)
                Debug.LogWarning($"[ModularSingleLevelHouseGeneratorTool] Window '{windowGo.name}' has no " +
                                 "non-trigger collider covering its aperture — the broken window will not be enterable.");
        }

        /// <summary>
        ///     Gives the pane its own health pool and stops it deleting itself on death: the swap to the broken
        ///     mesh happens from the death callback, so the pane that is being replaced must survive it.
        /// </summary>
        private static void ConfigureWindowHealth(GameObject closedPane, BreakableWindowSettings settings)
        {
            var health = closedPane.GetComponentInChildren<StructureHealth>(true);
            if (health == null)
                health = closedPane.AddComponent<StructureHealth>();

            health.SetMaxHealth(settings.maxHealth, true);
            health.SetDestroyGameObjectOnDeath(false);
        }

        /// <summary>The tuning asset, or an in-memory default when the project has none yet.</summary>
        private static BreakableWindowSettings ResolveBreakableWindowSettings()
        {
            if (s_breakableWindowSettings != null) return s_breakableWindowSettings;

            s_breakableWindowSettings = AssetDatabase.LoadAssetAtPath<BreakableWindowSettings>(
                BreakableWindowSettingsPath);
            s_breakableWindowSettings ??= ScriptableObject.CreateInstance<BreakableWindowSettings>();
            return s_breakableWindowSettings;
        }

        /// <summary>
        ///     The blocking collider over the opening — the wall panel's MeshCollider. Skips the kit's
        ///     trigger SphereColliders (the Building Socket markers) and prefers a mesh collider when present.
        /// </summary>
        private static Collider FindApertureCollider(GameObject windowGo)
        {
            var colliders = windowGo.GetComponentsInChildren<Collider>(true);
            Collider fallback = null;

            for (var i = 0; i < colliders.Length; i++)
            {
                var candidate = colliders[i];
                if (candidate == null || candidate.isTrigger) continue;
                if (candidate is SphereCollider) continue;

                if (candidate is MeshCollider) return candidate;
                fallback ??= candidate;
            }

            return fallback;
        }

        private static void PlacePlannedRoomContent(GenerationContext context, Transform root, Transform wallsParent)
        {
            if (context.Plan.FloorRoomPlans.Count == 0)
                return;

            var roomsLabelParent = new GameObject("Rooms");
            roomsLabelParent.transform.SetParent(root, false);
            var roomsVisualParent = new GameObject("RoomVisuals");
            roomsVisualParent.transform.SetParent(root, false);

            foreach (var floorPlan in context.Plan.FloorRoomPlans)
            {
                if (floorPlan.Rooms.Count == 0)
                    continue;

                var levelOffset = context.Plan.SkyscraperMode
                    ? context.Plan.FloorOffsets[floorPlan.Level]
                    : Vector3.zero;

                var levelRoomsParent = new GameObject($"L{floorPlan.Level}");
                levelRoomsParent.transform.SetParent(roomsLabelParent.transform, false);

                PlaceInteriorWalls(
                    floorPlan.InteriorWalls,
                    (context.Prefabs.Wall, context.Prefabs.Doorway, context.Prefabs.InteriorDoor),
                    context,
                    wallsParent,
                    floorPlan.FloorY,
                    levelOffset,
                    floorPlan);
                PlaceArchSpans(
                    floorPlan.ArchSpans,
                    context.Prefabs,
                    wallsParent,
                    floorPlan.FloorY,
                    levelOffset);
                var labelCtx = new RoomLabelCtx(levelRoomsParent.transform, floorPlan.FloorY, floorPlan.Level, levelOffset);
                CreateRoomLabels(floorPlan.Rooms, floorPlan.RoomAt,
                    floorPlan.FloorPlanWidth, floorPlan.FloorPlanDepth, in labelCtx);

                if (context.Settings.CreateRoomFloorVisuals)
                {
                    var visCtx = new RoomVisualCtx(roomsVisualParent.transform, floorPlan.FloorY + 0.11f, floorPlan.Level, levelOffset);
                    CreateRoomFloorVisuals(floorPlan.Rooms, floorPlan.RoomAt,
                        new Vector2Int(floorPlan.FloorPlanWidth, floorPlan.FloorPlanDepth), in visCtx);
                }
            }

            // One walk here, after every label exists, instead of rediscovery later. A room emits one
            // RoomVolume per cell RECTANGLE, so this is the authoritative per-rectangle floor description
            // that room-layout placement keys on. Cleared first so a re-run cannot append to a stale set.
            context.RoomVolumes.Clear();
            roomsLabelParent.GetComponentsInChildren(true, context.RoomVolumes);
        }

        /// <summary>
        ///     Places floor-slab ceiling tiles above each room to close the interior volume.
        ///     For non-top floors the upper-level floor grid already serves as a ceiling,
        ///     so only the topmost floor's rooms get ceiling tiles.
        ///     Stairwell landing cells are skipped so stairs can pass through.
        /// </summary>
        private static void PlaceRoomCeilings(GenerationContext context, Transform[] ceilingLevelParents)
        {
            if (context.Plan.FloorRoomPlans.Count == 0)
                return;

            var topLevel = context.Plan.FloorCount - 1;
            var slabPrefab = context.Prefabs.UpperFloor != null ? context.Prefabs.UpperFloor : context.Prefabs.Floor;
            if (slabPrefab == null)
                return;

            // Flat roofs sit directly on the ceiling slab so it should be thinner.
            // Shed roofs need a tiny Y offset so ceilings don't z-fight with panels.
            var (ceilingYScale, ceilingYOffset) = GetCeilingAdjustments(context);

            foreach (var floorPlan in context.Plan.FloorRoomPlans)
            {
                // Skip non-top floors — upper-level floor slabs already serve as ceilings.
                if (floorPlan.Level != topLevel)
                    continue;

                if (floorPlan.Rooms.Count == 0)
                    continue;

                var levelOffset = context.Plan.SkyscraperMode
                    ? context.Plan.FloorOffsets[floorPlan.Level]
                    : Vector3.zero;

                // Ceiling sits at the top of perimeter walls for this level.
                var ceilingY = floorPlan.FloorY + WallHeight + ceilingYOffset;

                var levelParent = ceilingLevelParents[floorPlan.Level];
                var ctx = new CeilingTileCtx(levelParent, slabPrefab, ceilingY, floorPlan.Level, levelOffset, ceilingYScale);
                for (var ri = 0; ri < floorPlan.Rooms.Count; ri++)
                    PlaceRoomCeilingTiles(in ctx, floorPlan.Rooms[ri].Name, ri,
                        floorPlan.RoomAt, floorPlan.Rooms[ri], context.Plan.SkipUpperLandingFloors);
            }
        }

        private static (float scale, float offset) GetCeilingAdjustments(GenerationContext context)
        {
            var isFlat = context.ActiveRoofType != null && context.ActiveRoofType.Style == RoofStyle.Flat;
            var isShed = context.ActiveRoofType != null && context.ActiveRoofType.Style == RoofStyle.Shed;
            return (isFlat ? 0.4f : 1f, isShed ? -0.01f : 0f);
        }

        private readonly struct CeilingTileCtx
        {
            public readonly Transform FloorsParent;
            public readonly GameObject SlabPrefab;
            public readonly float CeilingY;
            public readonly int Level;
            public readonly Vector3 LevelOffset;
            public readonly float YScale;

            public CeilingTileCtx(Transform floorsParent, GameObject slabPrefab,
                float ceilingY, int level, Vector3 levelOffset, float yScale)
            {
                FloorsParent = floorsParent;
                SlabPrefab = slabPrefab;
                CeilingY = ceilingY;
                Level = level;
                LevelOffset = levelOffset;
                YScale = yScale;
            }
        }

        private static void PlaceRoomCeilingTiles(
            in CeilingTileCtx ctx, string roomName, int roomIndex,
            int[,] roomAt, RoomRegion fallbackRoom,
            HashSet<FloorCell> skipCells)
        {
            if (roomAt != null)
            {
                var gridW = roomAt.GetLength(0);
                var gridD = roomAt.GetLength(1);
                for (var ix = 0; ix < gridW; ix++)
                {
                    for (var iz = 0; iz < gridD; iz++)
                    {
                        if (roomAt[ix, iz] != roomIndex) continue;
                        if (skipCells != null && skipCells.Contains(new FloorCell(ctx.Level, ix, iz))) continue;
                        PlaceSingleCeilingTile(in ctx, roomName, ix, iz);
                    }
                }
                return;
            }

            for (var ix = fallbackRoom.Ix0; ix < fallbackRoom.Ix1; ix++)
            {
                for (var iz = fallbackRoom.Iz0; iz < fallbackRoom.Iz1; iz++)
                {
                    if (skipCells != null && skipCells.Contains(new FloorCell(ctx.Level, ix, iz))) continue;
                    PlaceSingleCeilingTile(in ctx, roomName, ix, iz);
                }
            }
        }

        private static void PlaceSingleCeilingTile(
            in CeilingTileCtx ctx, string roomName, int ix, int iz)
        {
            var go = PrefabUtility.InstantiatePrefab(ctx.SlabPrefab, ctx.FloorsParent) as GameObject;
            if (go == null) return;

            go.name = $"Ceiling_{roomName}_L{ctx.Level}_{ix}_{iz}";
            go.transform.localPosition = new Vector3(
                ix * CellSize + ctx.LevelOffset.x, ctx.CeilingY, iz * CellSize + ctx.LevelOffset.z);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(1f, ctx.YScale, 1f);
        }

        private readonly struct RoomVisualCtx
        {
            public readonly Transform Parent;
            public readonly float VisualY;
            public readonly int LevelIndex;
            public readonly Vector3 OriginOffset;

            public RoomVisualCtx(Transform parent, float visualY, int levelIndex, Vector3 originOffset)
            {
                Parent = parent;
                VisualY = visualY;
                LevelIndex = levelIndex;
                OriginOffset = originOffset;
            }
        }

        /// <summary>
        ///     Creates transparent coloured quad meshes on the floor surface for each room,
        ///     similar to city district lot fills. Colour is keyed to <see cref="RoomType"/>.
        /// </summary>
        private static void CreateRoomFloorVisuals(
            System.Collections.Generic.List<RoomRegion> rooms,
            int[,] roomAt, Vector2Int gridSize, in RoomVisualCtx ctx)
        {
            if (rooms.Count == 0) return;

            if (roomAt != null && roomAt.GetLength(0) == gridSize.x && roomAt.GetLength(1) == gridSize.y)
                CreatePerCellRoomVisuals(rooms, roomAt, gridSize, in ctx);
            else
                CreateBoundingBoxRoomVisuals(rooms, in ctx);
        }

        private static void CreatePerCellRoomVisuals(
            System.Collections.Generic.List<RoomRegion> rooms,
            int[,] roomAt, Vector2Int gridSize, in RoomVisualCtx ctx)
        {
            var cellSize = CellSize;
            var halfCell = cellSize * 0.5f;
            var gd = gridSize.y;

            var roomCells = new System.Collections.Generic.List<int>[rooms.Count];
            for (var ri = 0; ri < rooms.Count; ri++)
                roomCells[ri] = new System.Collections.Generic.List<int>();

            for (var iz = 0; iz < gridSize.y; iz++)
                for (var ix = 0; ix < gridSize.x; ix++)
                {
                    var ri = roomAt[ix, iz];
                    if (ri >= 0 && ri < rooms.Count)
                        roomCells[ri].Add(ix * gd + iz);
                }

            for (var ri = 0; ri < rooms.Count; ri++)
            {
                if (roomCells[ri].Count == 0) continue;
                var room = rooms[ri];
                var quadCount = roomCells[ri].Count;
                var meshVerts = new Vector3[quadCount * 4];
                var meshTris = new int[quadCount * 6];

                for (var q = 0; q < quadCount; q++)
                {
                    var idx = roomCells[ri][q];
                    var ix = idx / gd;
                    var iz = idx % gd;
                    var cx = ix * cellSize + ctx.OriginOffset.x;
                    var cz = iz * cellSize + ctx.OriginOffset.z;
                    var inset = 0.02f;
                    var hi = halfCell - inset;
                    meshVerts[q * 4 + 0] = new Vector3(cx - hi, 0f, cz - hi);
                    meshVerts[q * 4 + 1] = new Vector3(cx + hi, 0f, cz - hi);
                    meshVerts[q * 4 + 2] = new Vector3(cx + hi, 0f, cz + hi);
                    meshVerts[q * 4 + 3] = new Vector3(cx - hi, 0f, cz + hi);
                    var b = q * 4;
                    meshTris[q * 6 + 0] = b; meshTris[q * 6 + 1] = b + 2; meshTris[q * 6 + 2] = b + 1;
                    meshTris[q * 6 + 3] = b; meshTris[q * 6 + 4] = b + 3; meshTris[q * 6 + 5] = b + 2;
                }

                var mesh = new Mesh { name = $"RoomCells_{room.Name}_L{ctx.LevelIndex}" };
                mesh.vertices = meshVerts;
                mesh.triangles = meshTris;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                var go = new GameObject($"RoomVis_{room.Name}_L{ctx.LevelIndex}");
                go.transform.SetParent(ctx.Parent, false);
                go.transform.localPosition = new Vector3(0f, ctx.VisualY, 0f);
                go.transform.localRotation = Quaternion.identity;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = CreateRoomVisualMaterial(room.Name, ctx.LevelIndex, ResolveRandomizedRoomColor(room.RoomType, room.Name));
                _bakedMeshes.Add(mesh);
                _bakedMaterials.Add(mr.sharedMaterial);
            }
        }

        private static void CreateBoundingBoxRoomVisuals(
            System.Collections.Generic.List<RoomRegion> rooms, in RoomVisualCtx ctx)
        {
            foreach (var room in rooms)
            {
                var w = (room.Ix1 - room.Ix0) * CellSize;
                var d = (room.Iz1 - room.Iz0) * CellSize;
                if (w <= 0f || d <= 0f) continue;
                var cx = (room.Ix0 + room.Ix1) * 0.5f * CellSize - CellSize * 0.5f + ctx.OriginOffset.x;
                var cz = (room.Iz0 + room.Iz1) * 0.5f * CellSize - CellSize * 0.5f + ctx.OriginOffset.z;

                var hw = w * 0.5f;
                var hd = d * 0.5f;
                var verts = new Vector3[]
                {
                    new Vector3(-hw, 0f, -hd), new Vector3( hw, 0f, -hd),
                    new Vector3( hw, 0f,  hd), new Vector3(-hw, 0f,  hd)
                };
                var tris = new int[] { 0, 2, 1, 0, 3, 2 };

                var mesh = new Mesh { name = $"RoomQuad_{room.Name}_L{ctx.LevelIndex}" };
                mesh.vertices = verts;
                mesh.triangles = tris;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                var go = new GameObject($"RoomVis_{room.Name}_L{ctx.LevelIndex}");
                go.transform.SetParent(ctx.Parent, false);
                go.transform.localPosition = new Vector3(cx, ctx.VisualY, cz);
                go.transform.localRotation = Quaternion.identity;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = CreateRoomVisualMaterial(room.Name, ctx.LevelIndex, ResolveRandomizedRoomColor(room.RoomType, room.Name));
                _bakedMeshes.Add(mesh);
                _bakedMaterials.Add(mr.sharedMaterial);
            }
        }

        private static Material CreateRoomVisualMaterial(string roomName, int levelIndex, Color color)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard"));
            mat.name = $"RoomMat_{roomName}_L{levelIndex}";
            mat.color = color;
            if (mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = 3001;
            }
            return mat;
        }

        /// <summary>
        ///     How far a wall piece — or the leaf or frame on it — is nudged sideways, so it moves toward
        ///     the SMALLER of the two rooms it separates.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Magnitude is half the kit wall's thickness: a wall centred on the seam straddles it, leaving
        ///     half a thickness in each room, so this shifts it by that much.
        ///     </para>
        ///     <para>
        ///     The SIGN follows room SIZE, not a fixed direction. A hand-corrected 3x3 pair is what settled
        ///     it: IntWall_DoorFrame_1_3 belongs at x=0.000 between Hallway (x -1.5..1.5) and Bedroom
        ///     (x 1.5..7.5), and IntWall_2_3_00 at x=3.000 between Bedroom and LivingRoom — in both cases
        ///     toward the smaller room. An earlier attempt signed this by the piece's rotation instead,
        ///     which is right for whichever pieces happen to face that way and wrong for the rest; the 3x3
        ///     is the case that exposed it.
        ///     </para>
        ///     <para>
        ///     Falls back to no nudge when the grid cannot answer — an absent plan, a seam off the grid, or
        ///     two equal rooms — so a piece is never moved on a guess.
        ///     </para>
        /// </remarks>
        /// <summary>
        ///     How far every interior piece is pulled toward the middle of the footprint, along X only.
        /// </summary>
        /// <remarks>
        ///     Half the kit wall's thickness. Kept as one constant so the wall, the door leaf and the door
        ///     frame cannot be pulled by different amounts.
        /// </remarks>
        private const float InteriorWallInset = 0.05f;

        /// <summary>
        ///     Pulls an interior piece 0.05 toward the middle of the footprint, on its THICKNESS axis.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The thickness axis is the one the pull applies to: X for a piece running along Z, Z for one
        ///     running along X. That is the axis where the piece meets its seam, so it is the one that
        ///     decides whether the wall sits flush; the run axis is left exactly where the plan put it, so a
        ///     piece's END never moves and cannot poke into a perpendicular wall at a junction.
        ///     </para>
        ///     <para>
        ///     Settled by a hand-corrected 4x4, which is the file that carries BOTH families corrected: its
        ///     alongZ pieces sit at x = 1.550 and 4.550, its alongX pieces at z = 1.550 and 7.450, and every
        ///     one of those is 0.05 nearer the footprint centre than its seam. Earlier attempts applied the
        ///     move on X only, or on both axes, and each matched some buildings and not others.
        ///     </para>
        ///     <para>
        ///     DIRECTION points TOWARD the centre, which every hand-corrected file read so far agrees with: a
        ///     4x6 puts its seam-4.5 pieces at 4.550 against a centre of 7.5, and its seam-13.5 pieces at
        ///     13.450. The opposite direction was tried on request and reverted — it broke other pieces.
        ///     </para>
        ///     <para>
        ///     A piece whose seam sits exactly ON the centre line takes the positive branch, which is a coin
        ///     flip by construction: two 4x6 files both reported correct differ on that one piece (4.500
        ///     vs 4.450).
        ///     </para>
        /// </remarks>
        /// <summary>
        ///     The pull for one piece, along its THICKNESS axis, toward the middle of the footprint.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Thickness axis only: X for a piece running along Z, Z for one running along X. That is the
        ///     axis where the piece meets its seam; the run axis is left exactly where the plan put it, so a
        ///     piece's END never moves and cannot poke into a perpendicular wall at a junction.
        ///     </para>
        ///     <para>
        ///     The centre rule holds for 158 of the 160 pieces across eleven hand-corrected buildings. A
        ///     refinement that pulled toward the SMALLER adjacent room instead was tried, to capture the two
        ///     exceptions, and reverted: it moved doorways that the corrected files leave alone and caused
        ///     more harm than the two pieces it fixed.
        ///     </para>
        /// </remarks>
        private static Vector3 ThicknessPull(GenerationContext context, PlannedInteriorWallSegment wall,
            float amount)
        {
            var toward = TowardCentre(context, wall.Segment.Position, amount);
            return AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongZ
                ? new Vector3(toward.x, 0f, 0f)
                : new Vector3(0f, 0f, toward.z);
        }

        private static Vector3 TowardCentre(GenerationContext context, Vector3 position, float amount)
        {
            var plan = context.Plan;

            // (width - 1) * CellSize / 2, NOT width * CellSize / 2. Cell centres run 0 .. (width-1)*CellSize,
            // so the middle of a 4-wide footprint is 4.5 — the midpoint between cells 0 and 9. The wrong
            // form gives 6.0 for that building, a full half-cell off, and would pull every piece toward the
            // wrong line while still looking plausible.
            var centreX = (plan.Width - 1) * CellSize * 0.5f;
            var centreZ = (plan.Depth - 1) * CellSize * 0.5f;

            // STRICTLY below the centre takes the + pull; a seam ON the centre takes the - pull.
            //
            // A seam coincides with the centre line exactly when the dimension is EVEN, and then exactly
            // one seam per even axis does — a 4-wide footprint's centre 4.5 is also the seam between
            // cells 1 and 2. There the rule "toward the centre" has no answer: the two cells are
            // equidistant. `<=` answered `+` by accident of the operator, and a hand-corrected 4x5 has
            // that seam's only piece at 4.45, i.e. `-`. Measured on 4x5_2: run=Z, seam x=4.5,
            // centreX=4.5, corrected +0.05 -> -0.05.
            //
            // The tolerance is what makes the tie detection robust: a seam that arrives as 4.4999999
            // still resolves to `-` rather than flipping to `+` on a float representation.
            const float tieEpsilon = 1e-4f;
            var offsetX = position.x < centreX - tieEpsilon ? amount : -amount;
            var offsetZ = position.z < centreZ - tieEpsilon ? amount : -amount;

            return new Vector3(offsetX, 0f, offsetZ);
        }

        /// <summary>Places every planned interior wall piece for one floor.</summary>
        private static void PlaceInteriorWalls(
            System.Collections.Generic.List<PlannedInteriorWallSegment> plannedWalls,
            (GameObject wall, GameObject doorway, GameObject interiorDoor) prefabs,
            GenerationContext context,
            Transform parent,
            float wallY,
            Vector3 originOffset,
            FloorRoomPlan floorPlan)
        {
            // Trim same-seam overlaps before anything is placed, so no piece is positioned from a span that
            // is about to change under it.
            ButSameSeamWalls(plannedWalls);

            foreach (var plannedWall in plannedWalls)
                PlaceInteriorWallSegment(plannedWall, prefabs, context, parent, wallY, originOffset, floorPlan);
        }

        /// <summary>
        ///     Ends every pair of collinear interior pieces so they BUTT, leaving no overlap and no gap.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Stated rule: two walls on the same seam must meet, never overlap. Measured on a corrected 6x5
        ///     where one alongX piece ran to x=7.55 while the next began at x=7.50 — a 5 cm overlap, which
        ///     reads as a bump of extra thickness at the joint rather than as a seam.
        ///     </para>
        ///     <para>
        ///     Each piece is a prefab of FIXED length, so a piece is slid along its run axis by HALF the
        ///     overlap — half from each side. A wall's cap is flat, so two butted pieces leave no gap.
        ///     Taking the whole overlap off one piece would move a wall that may already be correct, which
        ///     is why the correction is split.
        ///     </para>
        ///     <para>
        ///     Door frames and leaves are skipped: they sit ON a wall, so trimming them against it would
        ///     shorten a door. Pairs that merely touch have zero overlap on the run axis and are left alone.
        ///     </para>
        /// </remarks>
        private static void ButSameSeamWalls(List<PlannedInteriorWallSegment> walls)
        {
            const float tol = 0.0005f;
            const float runLength = CellSize;

            for (var i = 0; i < walls.Count; i++)
            for (var j = i + 1; j < walls.Count; j++)
            {
                var a = walls[i];
                var b = walls[j];

                if (a.IsDoorway || b.IsDoorway) continue;

                var axisA = AxisOf(a.Segment.Rotation);
                var axisB = AxisOf(b.Segment.Rotation);
                if (axisA != axisB) continue;

                var alongZ = axisA == WallRunAxis.AlongZ;
                var lineA = alongZ ? a.Segment.Position.x : a.Segment.Position.z;
                var lineB = alongZ ? b.Segment.Position.x : b.Segment.Position.z;
                if (Mathf.Abs(lineA - lineB) > tol) continue;

                var centreA = alongZ ? a.Segment.Position.z : a.Segment.Position.x;
                var centreB = alongZ ? b.Segment.Position.z : b.Segment.Position.x;
                var aLo = centreA - runLength * 0.5f;
                var aHi = centreA + runLength * 0.5f;
                var bLo = centreB - runLength * 0.5f;
                var bHi = centreB + runLength * 0.5f;

                // Spans that merely touch give zero, which is already the wanted state.
                var overlap = Mathf.Min(aHi, bHi) - Mathf.Max(aLo, bLo);
                if (overlap <= tol) continue;

                // Slide them apart by half each, so the two ends land on the same point.
                var half = overlap * 0.5f;
                var aIsLow = centreA <= centreB;
                OffsetAlongRun(walls, i, aIsLow ? -half : half);
                OffsetAlongRun(walls, j, aIsLow ? half : -half);
            }
        }

        /// <summary>Pulls one end in by <paramref name="by" />, keeping the piece's opposite end fixed.</summary>
        /// <summary>
        ///     Slides one piece along its run axis by <paramref name="delta" />, replacing it in the list.
        /// </summary>
        /// <remarks>
        ///     Replaced rather than mutated because <c>WallSegment</c> and the <c>Segment</c> field holding
        ///     it are both readonly, and because a struct read out of a List is a copy — writing to the
        ///     local would be lost.
        /// </remarks>
        private static void OffsetAlongRun(List<PlannedInteriorWallSegment> walls, int index, float delta)
        {
            var planned = walls[index];
            var axis = AxisOf(planned.Segment.Rotation);

            var offset = axis == WallRunAxis.AlongX
                ? new Vector3(delta, 0f, 0f)
                : new Vector3(0f, 0f, delta);

            var moved = new WallSegment(planned.Segment.Position + offset, planned.Segment.Rotation);
            walls[index] = new PlannedInteriorWallSegment(moved, planned.RoomA, planned.RoomB,
                planned.SegmentIndex, planned.IsDoorway);
        }

        private static void PlaceInteriorWallSegment(
            PlannedInteriorWallSegment plannedWall,
            (GameObject wall, GameObject doorway, GameObject interiorDoor) prefabs,
            GenerationContext context,
            Transform parent,
            float wallY,
            Vector3 originOffset,
            FloorRoomPlan floorPlan)
        {
            var (prefab, isOverrideDoor) = ResolveInteriorWallPrefab(plannedWall, prefabs);
            if (prefab == null)
                return;

            // Place kit doorway frame behind override doors
            if (isOverrideDoor && prefabs.doorway != null)
                PlaceDoorFrame(plannedWall, prefabs.doorway, parent, wallY, originOffset, context, floorPlan);

            var go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (go == null)
                return;

            go.name = plannedWall.IsDoorway
                ? $"IntWall_Door_{plannedWall.RoomA}_{plannedWall.RoomB}"
                : $"IntWall_{plannedWall.RoomA}_{plannedWall.RoomB}_{plannedWall.SegmentIndex:D2}";

            // Pulled 0.05 toward the middle of the house on the piece's thickness axis. See ThicknessPull:
            // the run is untouched, so both ends stay where the plan put them.
            var toward = ThicknessPull(context, plannedWall, InteriorWallInset);
            go.transform.localPosition = new Vector3(
                plannedWall.Segment.Position.x + originOffset.x + toward.x, wallY,
                plannedWall.Segment.Position.z + originOffset.z + toward.z);
            go.transform.localRotation = plannedWall.Segment.Rotation;

            if (isOverrideDoor)
                ApplyDoorAdapter(go, context, isExterior: false);
        }

        private static (GameObject prefab, bool isOverrideDoor) ResolveInteriorWallPrefab(
            PlannedInteriorWallSegment plannedWall,
            (GameObject wall, GameObject doorway, GameObject interiorDoor) prefabs)
        {
            if (!plannedWall.IsDoorway)
                return (prefabs.wall, false);

            var prefab = prefabs.interiorDoor ?? prefabs.doorway;
            var isOverrideDoor = prefabs.interiorDoor != null && prefab != prefabs.doorway;
            return (prefab, isOverrideDoor);
        }

        private static void PlaceDoorFrame(
            PlannedInteriorWallSegment plannedWall,
            GameObject doorwayPrefab,
            Transform parent,
            float wallY,
            Vector3 originOffset,
            GenerationContext context,
            FloorRoomPlan floorPlan)
        {
            var doorFrame = PrefabUtility.InstantiatePrefab(doorwayPrefab, parent) as GameObject;
            if (doorFrame == null)
                return;

            doorFrame.name = $"IntWall_DoorFrame_{plannedWall.RoomA}_{plannedWall.RoomB}";

            // Same pull as the wall and leaf it belongs to, so a frame cannot drift off its own doorway.
            var toward = ThicknessPull(context, plannedWall, InteriorWallInset);
            doorFrame.transform.localPosition = new Vector3(
                plannedWall.Segment.Position.x + originOffset.x + toward.x, wallY,
                plannedWall.Segment.Position.z + originOffset.z + toward.z);
            doorFrame.transform.localRotation = plannedWall.Segment.Rotation;
            SetFrameMaterials(doorFrame, context);
        }

        private readonly struct RoomLabelCtx
        {
            public readonly Transform Parent;
            public readonly float FloorY;
            public readonly int FloorIndex;
            public readonly Vector3 OriginOffset;

            public RoomLabelCtx(Transform parent, float floorY, int floorIndex, Vector3 originOffset)
            {
                Parent = parent;
                FloorY = floorY;
                FloorIndex = floorIndex;
                OriginOffset = originOffset;
            }
        }

        private static void CreateRoomLabels(System.Collections.Generic.List<RoomRegion> rooms,
            int[,] roomAt, int gridW, int gridD, in RoomLabelCtx ctx)
        {
            for (var ri = 0; ri < rooms.Count; ri++)
                PlaceRoomLabel(rooms[ri], ri, roomAt, gridW, gridD, in ctx);
        }

        private static void PlaceRoomLabel(RoomRegion room, int ri,
            int[,] roomAt, int gridW, int gridD, in RoomLabelCtx ctx)
        {
            var rects = DecomposeRoom(roomAt, gridW, gridD, ri);
            if (rects.Count == 0) return;

            // One GameObject per ROOM, carrying one RoomVolume per RECTANGLE the room's cells form.
            //
            // WHY NOT ONE BOUNDING BOX PER ROOM. A room's cells need not form a rectangle. MEASURED on a
            // generated 5x5 whose ledger reports `Kitchen cells=5 rect=9`: the Kitchen is an L — the top row
            // plus the right column — so its bounding rectangle is the full 3x3 and the missing 2x2 corner
            // belongs to the Bedroom. Emitting one box from that rectangle made the Bedroom volume
            // x[4.5..10.5] z[-1.5..10.5] and the Kitchen volume x[4.5..13.5] z[4.5..13.5], which OVERLAP by
            // 6 x 6 m — a 2x2 block of floor claimed by two rooms at once, and the kitchen's real shape
            // reported as a plain 9x9 square.
            //
            // Cell (ix,iz) centres on `ix * CellSize - CellSize * 0.5` — the slab/room-visual frame, which is
            // where the room VISUALS and the floor slabs sit. A span of cells ix0..ix1 therefore runs from
            // half a cell before the FIRST cell's centre to half a cell before one PAST the last, so both
            // bounds are the SAME `ix * CellSize - CellSize * 0.5` expression, evaluated at ix0 and at ix1 + 1.
            // That is why the half-cell term keeps its sign on both, and it spans exactly one cell per cell.
            //
            // MEASURED DEFECT, twice, in both directions, while the term had the wrong sign: with
            // `+ CellSize * 0.5f` on max EVERY volume is 1.5 m too large on both axes and offset half a cell
            // up-and-right — on a generated 6x6 the LivingRoom volume read x[-1.5..10.5] z[-1.5..13.5] for a
            // 3x4 span, Dining reached x,z = 19.5 on a building that ends at x,z = 15, and NINE of the fifteen
            // room pairs overlapped. Dropping the half cell from max instead (`ix1 * CellSize`) makes every
            // volume exactly ONE CELL SHORT. RoomVolume is read at runtime
            // (ZombieManager.SpawnPlacementNavMesh keeps spawns out of room interiors), so either error tells
            // spawn placement the wrong shape for every room in every building.
            var label = new GameObject($"{room.Name}_L{ctx.FloorIndex}");
            label.transform.SetParent(ctx.Parent, false);

            for (var i = 0; i < rects.Count; i++)
            {
                var rect = rects[i];
                PlaceRoomVolume(label, room, rect, ctx);
            }
        }

        private static void PlaceRoomVolume(GameObject label, RoomRegion room,
            RoomRect rect, RoomLabelCtx ctx)
        {
            var volume = label.AddComponent<RoomVolume>();
            volume.roomName = room.Name;
            volume.floorIndex = ctx.FloorIndex;

            var minX = rect.Ix0 * CellSize - CellSize * 0.5f + ctx.OriginOffset.x;
            var maxX = (rect.Ix1 + 1) * CellSize - CellSize * 0.5f + ctx.OriginOffset.x;
            var minZ = rect.Iz0 * CellSize - CellSize * 0.5f + ctx.OriginOffset.z;
            var maxZ = (rect.Iz1 + 1) * CellSize - CellSize * 0.5f + ctx.OriginOffset.z;

            volume.boundsMin = new Vector3(minX, ctx.FloorY, minZ);
            volume.boundsMax = new Vector3(maxX, ctx.FloorY, maxZ);

            // The label goes on a small GameObject per RECTANGLE, parented to the room's own label, so that
            // each volume keeps its own transform — RoomVolume.WorldCentre and RandomFloorPoint both resolve
            // through transform.parent. Both bounds are in the PARENT's space, which is what those properties
            // already assume; the child is placed at the parent's origin.
            var child = new GameObject($"{room.Name}_L{ctx.FloorIndex}_{rect.Ix0}_{rect.Iz0}");
            child.transform.SetParent(label.transform, false);
            child.transform.localPosition = new Vector3(
                (minX + maxX) * 0.5f - ctx.OriginOffset.x,
                ctx.FloorY + 1f,
                (minZ + maxZ) * 0.5f - ctx.OriginOffset.z);
        }
    }
}
#endif
