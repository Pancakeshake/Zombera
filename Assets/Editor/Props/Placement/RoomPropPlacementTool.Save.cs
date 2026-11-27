#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     The SAVING half of <see cref="RoomPropPlacementTool"/>: writing a placement out as a layout
    ///     prefab.
    /// </summary>
    /// <remarks>
    ///     Split out because the parent file passed 600 lines, and because it is a genuinely separate job.
    ///     Staging and placing are scene work; saving is asset work, and the two failure modes do not
    ///     overlap — a placement can be perfect and its save still fail on a taken name or a read-only
    ///     folder.
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        // ── Saving ────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Writes the CURRENT SCENE CONTENTS of a room's container to a layout prefab, tagged so the
        ///     tool can reopen it.
        /// </summary>
        /// <remarks>
        ///     This is the hand-adjustment path. It deliberately does not re-run the placer, so whatever the
        ///     user moved is what lands on disk, and it marks the result
        ///     <see cref="RoomPropLayoutAuthoring.handAdjusted"/> so a later reader knows the positions are
        ///     not reproducible from the palette.
        /// </remarks>
        public static string SavePlacementToPrefab(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette,
            string folder, string fileName, bool handAdjusted, bool overwrite)
        {
            if (session?.Root == null || room == null)
                return "nothing staged to save";

            // FOUND, never created. This path exists to save what the user built by hand, so creating an
            // empty folder here would destroy their work and then report an empty placement.
            var container = FindRoomFolder(session, room);
            if (container == null)
                return $"no placement found in the scene for {room.Label} — place first, then save";

            if (container.childCount == 0)
                return "the placement folder is empty — nothing to save";

            // The folder's CHILDREN are the furniture; the folder itself is its place in the building
            // hierarchy and is deliberately not part of the layout.
            var saved = BuildLayoutAsset(
                container, room, palette, folder, fileName, handAdjusted, overwrite);

            return saved == null ? "save failed — see the console" : "Saved " + saved;
        }

        /// <summary>
        ///     Saves the WHOLE staged building back onto the prefab it was staged from.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS REPLACES PER-ROOM LAYOUT PREFABS. A generated building IS the unit that gets placed in the
        ///     world, so its furniture belongs in it. A layout written to a separate asset under
        ///     <c>Prop_Placement/&lt;Room&gt;/&lt;size&gt;</c> dresses whatever room of that size is stamped
        ///     later — a different thing from dressing the house that was just laid out, and one that quietly
        ///     couples two unrelated buildings through a shared asset.
        ///     </para>
        ///     <para>
        ///     IT SAVES THE STAGED ROOT AS IT STANDS, so a hand edit is captured exactly as made, which is
        ///     what a "save current layout" button has to mean. See <see cref="SavePlacementToPrefab" /> for
        ///     the per-room variant this supersedes.
        ///     </para>
        /// </remarks>
        public static string SaveStageToSourcePrefab(Session session)
        {
            if (session?.Root == null)
                return "nothing staged to save";

            if (string.IsNullOrEmpty(session.PrefabPath))
                return "the staged building has no source prefab to save to";

            PrefabUtility.SaveAsPrefabAsset(session.Root, session.PrefabPath);
            AssetDatabase.SaveAssets();

            // Read back rather than trusting the call: SaveAsPrefabAsset reports failure by returning null in
            // some paths and by doing nothing in others, and a "Saved" message that is wrong is worse than an
            // error.
            var written = AssetDatabase.LoadAssetAtPath<GameObject>(session.PrefabPath);
            if (written == null)
                return $"save failed — nothing at {session.PrefabPath}";

            var rooms = session.Rooms?.Count ?? 0;
            return $"Saved {session.Root.name} ({rooms} room(s)) to {session.PrefabPath}";
        }

        /// <summary>
        ///     Re-runs the placer for a room and writes the result straight to a layout prefab, without
        ///     disturbing the scene.
        /// </summary>
        /// <remarks>
        ///     The auto-save path. Building off-scene rather than reading the staged instance is what makes
        ///     it safe to leave switched on: it cannot capture a half-finished hand edit, and it is
        ///     repeatable.
        /// </remarks>
        /// <param name="seed">
        ///     The seed the placement on screen was made with. It is passed in rather than assumed, because a
        ///     prefab written from a DIFFERENT seed than the one the user is looking at saves a layout nobody
        ///     has seen — and since a place is now a re-roll by default, assuming 0 would do exactly that on
        ///     every auto-save.
        /// </param>
        public static string BuildLayoutPrefab(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette,
            string folder, string fileName, bool overwrite, int seed = 0)
        {
            if (session?.Root == null || room == null || palette == null)
                return "nothing to build from";

            if (!palette.ValidateAndLog())
                return $"palette '{palette.name}' is not placeable";

            var request = BuildRequest(room, palette, true, seed);
            if (UsesResidentialClutter(room.RoomName))
            {
                ApplyBedroomArchetype(session, room, palette, ref request, seed);
                ApplyLivingRoomArchetype(room, ref request);
            }
            var modules = palette.BuildModules();
            var placements = new List<RoomPropPlacement>(8);

            if (!TryPlanLayoutForSave(room, palette, request, modules, placements, out var reason))
                return "the placer declined this room: " + reason;

            var root = new GameObject(string.IsNullOrEmpty(fileName) ? "Layout" : fileName);
            try
            {
                var made = 0;
                for (var i = 0; i < placements.Count; i++)
                {
                    var p = placements[i];
                    if (p.Prefab == RoomPropPlacer.WasherPlaceholder)
                    {
                        CreateWasher(root.transform, p.Pivot, Quaternion.Euler(0f, p.Yaw, 0f));
                        made++;
                        continue;
                    }

                    var prefab = ResolveProp(palette, p.Prefab, p.Guid);
                    if (prefab == null)
                        continue;

                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
                    instance.transform.localPosition = p.Pivot;
                    instance.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
                    instance.name = p.Prefab;
                    made++;

                    made += InstantiateLocalChildren(root.transform, palette, p);
                    PlaceSurfaceClutter(room.RoomName, IsLivingRoom(room.RoomName) ? seed : seed + i,
                        modules, p, instance);
                }

                if (TryPlanResidentialCoffeeTable(room.RoomName, request, modules, placements, out var coffeeTable) &&
                    CreateCoffeeTable(root.transform, coffeeTable.Pivot, Quaternion.Euler(0f, coffeeTable.Yaw, 0f), seed))
                {
                    made++;
                    placements.Add(coffeeTable);
                    modules.Add(RoomPropPlacer.CoffeeTable);
                }

                var floorPlan = RoomPropPlacer.PlanFloorClutter(request, FloorFurnishingType(room, palette), seed,
                    RoomPropPlacer.TidinessFor(seed), modules, placements);
                made += CreateFloorClutter(root.transform, root.transform, Vector3.zero, floorPlan, false);

                if (made == 0)
                    return "the placer produced no instantiable props";

                return WriteLayoutAsset(root, room, palette, folder, fileName, false, overwrite);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static bool TryPlanLayoutForSave(
            RoomScan.RoomCandidate room, RoomPropPalette palette, RoomPlacementRequest request,
            List<RoomPropModule> modules, List<RoomPropPlacement> placements, out string reason)
        {
            var furnishingType = FloorFurnishingType(room, palette);
            if (RoomPropPlacer.UsesCheckedFloorFurniture(furnishingType))
            {
                RoomPropPlacer.PlanCirculationFurniture(request, palette, modules, placements, furnishingType);
                reason = null;
                return true;
            }

            reason = "no furniture layout with clear access";
            if (RoomPropPlacer.IsAccessPlannedResidentialRoom(room.RoomName))
                return RoomPropPlacer.TryPlanResidentialFurniture(request, palette, modules, placements, room.RoomName);

            if (!UsesFurnitureAccess(room.RoomName))
                return RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                    placements, out reason);

            return TryPlanFurniture(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                MinimumFurnitureSeats(room.RoomName), placements);
        }

        private static int InstantiateLocalChildren(
            Transform parent, RoomPropPalette palette, in RoomPropPlacement placement)
        {
            var rules = palette.ChildrenFor(placement.Prefab);
            rules.AddRange(palette.ChildrenForRole(placement.Role));
            var made = 0;

            for (var i = 0; i < rules.Count; i++)
            {
                // VARIANT-AWARE, like the scene path: a rule naming a STEM dresses the whole lounge in ONE
                // cushion rather than giving every seat the same prefab's first entry.
                var variants = ResolveChildVariants(palette, rules[i]);
                if (variants.Count == 0)
                    continue;

                var childPrefab = variants[0];

                if (HasSocketPair(rules[i]))
                {
                    made += InstantiateSocketChildren(parent, parent, placement, rules[i], variants);
                    continue;
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, parent);
                instance.transform.localPosition =
                    ChildRoomLocal(palette, placement, childPrefab, rules[i].height);
                instance.transform.localRotation = Quaternion.Euler(0f, placement.Yaw, 0f);
                instance.name = rules[i].prefabName;
                made++;
            }

            return made;
        }

        /// <summary>
        ///     Writes a set of placed prop objects out as a layout prefab, tagged for the tool.
        /// </summary>
        /// <param name="source">
        ///     The folder whose CHILDREN are the furniture. Its own wrapper objects are deliberately not
        ///     saved — a layout is the furniture in one room, not the room's place in the building
        ///     hierarchy.
        /// </param>
        /// <remarks>
        ///     <para>
        ///     The tag is added HERE rather than by the callers so every saved layout is discoverable, no
        ///     matter which path produced it.
        ///     </para>
        ///     <para>
        ///     THE CHILDREN ARE REBUILT UNDER A TEMPORARY ROOT rather than the folder being saved directly.
        ///     Since the shared hierarchy nests furniture under
        ///     <c>RoomLayouts/&lt;RoomType&gt;/&lt;Room&gt;</c>, saving the folder as-is would bake those
        ///     two wrapper objects into every layout prefab and then place a second copy of them when the
        ///     generator stamps that layout back into a building.
        ///     </para>
        /// </remarks>
        private static string BuildLayoutAsset(
            Transform source, RoomScan.RoomCandidate room, RoomPropPalette palette,
            string folder, string fileName, bool handAdjusted, bool overwrite)
        {
            var staging = new GameObject(string.IsNullOrEmpty(fileName) ? "Layout" : fileName);
            try
            {
                if (!CopyChildren(source, staging.transform))
                    return "the placement folder is empty — nothing to save";

                return WriteLayoutAsset(staging, room, palette, folder, fileName, handAdjusted, overwrite);
            }
            finally
            {
                Object.DestroyImmediate(staging);
            }
        }

        /// <summary>
        ///     Re-instances <paramref name="source"/>'s children under <paramref name="target"/>, so a
        ///     layout prefab links the ORIGINAL prop prefabs instead of nesting the scene objects.
        /// </summary>
        private static bool CopyChildren(Transform source, Transform target)
        {
            if (source == null)
                return false;

            var copied = 0;
            foreach (Transform child in source)
            {
                var prefab = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                if (prefab == null)
                {
                    Debug.LogWarning($"[PropPlacement] '{child.name}' is not an instance of a prop prefab, " +
                                     "so it cannot be written into a layout.");
                    continue;
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, target);
                instance.name = child.name;
                instance.transform.localPosition = child.localPosition;
                instance.transform.localRotation = child.localRotation;
                instance.transform.localScale = child.localScale;
                copied++;
            }

            return copied > 0;
        }

        /// <summary>Records how a layout was made, so a later reader knows what it is looking at.</summary>
        private static void TagLayout(
            RoomPropLayoutAuthoring authoring, RoomScan.RoomCandidate room,
            RoomPropPalette palette, bool handAdjusted)
        {
            authoring.roomTypeName = room.RoomName;
            authoring.cellsX = room.CellsX;
            authoring.cellsZ = room.CellsZ;
            authoring.handAdjusted = handAdjusted;
            authoring.sourcePalettePath = AssetDatabase.GetAssetPath(palette);
            authoring.authoredDoorWall = ResolveDoorWall(room);
            authoring.doorBand = palette.doorBand;
            authoring.windowBand = palette.windowBand;
            authoring.variantLabel = handAdjusted ? "hand" : "packed";
        }

        /// <summary>
        ///     Tags a prepared root and writes it to disk as a layout prefab.
        /// </summary>
        private static string WriteLayoutAsset(
            GameObject root, RoomScan.RoomCandidate room, RoomPropPalette palette,
            string folder, string fileName, bool handAdjusted, bool overwrite)
        {
            folder = RoomPropPalette.EnsureFolders(
                string.IsNullOrEmpty(folder) ? palette.ResolveOutputFolder(room.CellsX, room.CellsZ, true) : folder);

            if (!AssetDatabase.IsValidFolder(folder))
                return "folder not created: " + folder;

            var name = string.IsNullOrEmpty(fileName) ? DefaultLayoutName(room, folder) : fileName;
            var path = $"{folder}/{name}.prefab";

            if (!overwrite && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
                return $"'{path}' already exists — tick Overwrite, or change the name";

            // TAGGING IS BEST-EFFORT, deliberately. The tag is what lets the tool list saved layouts later,
            // but it is metadata about the prefab rather than part of it, so a tag that cannot be attached
            // must not lose the layout the user just built. Measured: AddComponent returns null for this
            // type from the CLI's in-memory script assembly — BoxCollider adds fine in the same context, so
            // it is a property of that host, not of this type — and an unguarded call failed the whole save.
            var authoring = root.GetComponent<RoomPropLayoutAuthoring>();
            if (authoring == null)
                authoring = root.AddComponent<RoomPropLayoutAuthoring>();

            if (authoring == null)
                Debug.LogWarning("[PropPlacement] Could not attach the layout tag to the saved prefab; the " +
                                 "layout was still written. Saved layouts will not be listed by the tool.");
            else
                TagLayout(authoring, room, palette, handAdjusted);

            // The world position is dropped before saving: a layout is placed BY the generator relative to
            // a room, so a prefab carrying a world offset would arrive somewhere else entirely.
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var saved = PrefabUtility.SaveAsPrefabAsset(root, path, out var success);
            if (!success || saved == null)
            {
                Debug.LogError($"[PropPlacement] Failed to save layout to {path}.");
                return null;
            }

            Debug.Log($"[PropPlacement] Saved layout '{path}' ({room.CellsX}x{room.CellsZ} cells, " +
                      $"handAdjusted={handAdjusted}).");

            return path;
        }

        /// <summary>
        ///     An unused layout file name for a room in the given folder, e.g. "Bathroom_1x2".
        /// </summary>
        /// <remarks>
        ///     Never reuses a taken name by default: two layouts for the same footprint are a legitimate
        ///     tier system, and silently replacing one is how a hand-adjusted layout gets lost.
        /// </remarks>
        public static string DefaultLayoutName(RoomScan.RoomCandidate room, string folder)
        {
            var baseName = $"{Sanitise(room.RoomName)}_{room.CellsX}x{room.CellsZ}";
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                return baseName;

            if (AssetDatabase.LoadAssetAtPath<GameObject>($"{folder}/{baseName}.prefab") == null)
                return baseName;

            for (var attempt = 2; attempt < 100; attempt++)
            {
                var candidate = $"{baseName}_{attempt}";
                if (AssetDatabase.LoadAssetAtPath<GameObject>($"{folder}/{candidate}.prefab") == null)
                    return candidate;
            }

            return baseName;
        }

        /// <summary>
        ///     The wall a room's doorway sits in, so a saved layout records which way it was drawn.
        /// </summary>
        public static DoorWall ResolveDoorWall(RoomScan.RoomCandidate room)
        {
            if (room.Doorways.Count == 0)
                return DoorWall.MinZ;

            var wall = RoomPropPlacer.WallOf(room.Interior, room.Doorways[0].Position, DoorWallTolerance);
            return wall switch
            {
                0 => DoorWall.MinZ,
                1 => DoorWall.MaxX,
                2 => DoorWall.MaxZ,
                3 => DoorWall.MinX,
                _ => DoorWall.MinZ,
            };
        }

        /// <summary>Strips characters that cannot appear in an asset file name.</summary>
        public static string Sanitise(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "Room";

            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                for (var j = 0; j < invalid.Length; j++)
                    if (chars[i] == invalid[j])
                    {
                        chars[i] = '_';
                        break;
                    }

            return new string(chars);
        }
    }
}
#endif
