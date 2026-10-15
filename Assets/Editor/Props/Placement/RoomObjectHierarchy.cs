#if UNITY_EDITOR
// RoomObjectHierarchy.cs
// The ONE definition of how furniture is arranged in a generated building's hierarchy. Both writers of
// that furniture - the modular building generator and the Build Prop Placement tool - build their
// containers through here, so a building dressed by either one reads the same way in the Hierarchy.
//
// WHY THIS IS SHARED RATHER THAN WRITTEN TWICE: the generator and the tool are two entry points into the
// same output. When the generator was alone it named its container "RoomLayouts" and hung every fixture
// directly off it, so a bathroom's bath, toilet and vanity sat as siblings of the living room's sofa with
// nothing but a name suffix to tell them apart. The tool then invented its own container name on top. Two
// independent naming schemes over one artifact means neither can be relied on by anything downstream.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The layout contract for room furniture: <c>RoomLayouts</c> ▸ room type ▸ room ▸ furniture.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE SHAPE:
    ///     <code>
    ///     RoomLayouts
    ///       Bathroom            ← one folder per room TYPE
    ///         Bathroom_L0       ← one folder per ROOM INSTANCE
    ///           BathTub06       ← the furniture
    ///           Toilet02
    ///       Kitchen
    ///         Kitchen_L0
    ///     </code>
    ///     </para>
    ///     <para>
    ///     A ROOM INSTANCE FOLDER, not one folder per type holding every room of that type. A building has
    ///     several bathrooms, and collapsing them into one folder makes it impossible to tell which fixture
    ///     belongs to which room — or to select, move or disable the contents of one room. It also matters
    ///     for SAVING: a layout prefab is written from ONE room's contents, so "everything under Bathroom"
    ///     is the wrong unit to hand to a save.
    ///     </para>
    ///     <para>
    ///     NAMES ARE DERIVED FROM THE ROOM VOLUME, the only authoritative record of a room's floor, rather
    ///     than from a running index. An index would shift when rooms are added or reordered, so a
    ///     re-generated building would not line up with anything already saved against it.
    ///     </para>
    /// </remarks>
    public static class RoomObjectHierarchy
    {
        /// <summary>Root container for everything the room-furnishing paths place.</summary>
        public const string RootName = "RoomLayouts";

        /// <summary>
        ///     The folder name for one room instance, e.g. <c>Bathroom_L0_X9_Z6</c>.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     FLOOR PLUS THE ROOM'S OWN CENTRE, rounded to whole metres so float noise from the generator
        ///     cannot produce two different names for one room.
        ///     </para>
        ///     <para>
        ///     X ALONE IS NOT ENOUGH, and this said it was for a long time — "two rooms of one type on one
        ///     floor never sit at the same X". MEASURED on a 15-floor building: 350 rooms resolve to 133
        ///     names, so 217 of them would share a folder. That is not cosmetic: ReplaceContainer calls
        ///     ClearPlaced before it places, so two rooms sharing a folder DELETE EACH OTHER'S FURNITURE and
        ///     the last one to run wins. Z costs nothing and makes the name unique for any layout the
        ///     generator can produce, because two rooms cannot occupy the same cell.
        ///     </para>
        /// </remarks>
        public static string RoomFolderName(string roomTypeName, int floorIndex, Vector3 roomCentre)
        {
            var type = string.IsNullOrEmpty(roomTypeName) ? "Room" : roomTypeName;
            return $"{type}_L{floorIndex}_X{Mathf.RoundToInt(roomCentre.x)}_Z{Mathf.RoundToInt(roomCentre.z)}";
        }

        /// <summary>
        ///     The <c>RoomLayouts</c> root under <paramref name="buildingRoot"/>, created when missing.
        /// </summary>
        public static Transform EnsureRoot(Transform buildingRoot)
        {
            if (buildingRoot == null)
                return null;

            var existing = buildingRoot.Find(RootName);
            if (existing != null)
                return existing;

            var root = new GameObject(RootName);
            root.transform.SetParent(buildingRoot, false);
            return root.transform;
        }

        /// <summary>
        ///     The folder for one room TYPE, created when missing.
        /// </summary>
        public static Transform EnsureRoomTypeFolder(Transform buildingRoot, string roomTypeName)
        {
            var root = EnsureRoot(buildingRoot);
            if (root == null)
                return null;

            var type = string.IsNullOrEmpty(roomTypeName) ? "Room" : roomTypeName;
            var existing = root.Find(type);
            if (existing != null)
                return existing;

            var folder = new GameObject(type);
            folder.transform.SetParent(root, false);
            return folder.transform;
        }

        /// <summary>
        ///     The folder for ONE ROOM INSTANCE, created when missing — this is what a room's furniture is
        ///     parented to, and what a saved layout is read from.
        /// </summary>
        /// <param name="roomCentre">
        ///     The centre of the room's floor, in the building's local space.
        /// </param>
        /// <remarks>
        ///     THE FOLDER SITS AT THE ROOM'S FLOOR CENTRE, and that position is load-bearing rather than
        ///     cosmetic. It makes every child's LOCAL position room-centred, which is the frame an authored
        ///     layout is placer-compatible in — the generator anchors a stamped layout at the room's
        ///     centroid. A folder left at the origin puts furniture at building-local coordinates inside the
        ///     saved prefab, so a layout saved from a room at x 9 stamps back in 9 m off.
        /// </remarks>
        public static Transform EnsureRoomFolder(
            Transform buildingRoot, string roomTypeName, int floorIndex, Vector3 roomCentre)
        {
            var typeFolder = EnsureRoomTypeFolder(buildingRoot, roomTypeName);
            if (typeFolder == null)
                return null;

            var name = RoomFolderName(roomTypeName, floorIndex, roomCentre);
            var existing = typeFolder.Find(name);
            if (existing != null)
                return existing;

            var folder = new GameObject(name);
            folder.transform.SetParent(typeFolder, false);
            folder.transform.localPosition = roomCentre;
            return folder.transform;
        }

        /// <summary>
        ///     Removes a room's furniture folder, leaving the room-type folder and the root in place.
        /// </summary>
        /// <remarks>
        ///     Deliberately does NOT prune the now-empty parents. An empty <c>Bathroom</c> folder is a
        ///     truthful statement that the type exists, and removing it would make the hierarchy reshuffle
        ///     under the user between a clear and the next place.
        /// </remarks>
        public static void ClearRoomFolder(
            Transform buildingRoot, string roomTypeName, int floorIndex, Vector3 roomCentre)
        {
            var typeFolder = EnsureRoomTypeFolder(buildingRoot, roomTypeName);
            if (typeFolder == null)
                return;

            var existing = typeFolder.Find(RoomFolderName(roomTypeName, floorIndex, roomCentre));
            if (existing != null)
                Object.DestroyImmediate(existing.gameObject);
        }

        /// <summary>
        ///     Every room-instance folder under one room type, for callers that need to walk them.
        /// </summary>
        public static Transform[] RoomFolders(Transform buildingRoot, string roomTypeName)
        {
            var typeFolder = EnsureRoomTypeFolder(buildingRoot, roomTypeName);
            if (typeFolder == null)
                return System.Array.Empty<Transform>();

            var found = new System.Collections.Generic.List<Transform>(typeFolder.childCount);
            for (var i = 0; i < typeFolder.childCount; i++)
                found.Add(typeFolder.GetChild(i));

            return found.ToArray();
        }
    }
}
#endif
