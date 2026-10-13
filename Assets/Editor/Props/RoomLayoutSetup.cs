#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Wires the hand-authored room-layout prefabs into <see cref="RoomSettings.LayoutSets"/>, which is
    ///     the list the generator reads when it stamps a layout into a room.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A SETUP TOOL RATHER THAN A MANUAL INSPECTOR EDIT. The list is the single switch that turns
    ///     layout placement on for a room type; leaving it to a hand-edit means the feature ships silently
    ///     inert, and the generator's only symptom is that rooms keep getting scattered props. Running this
    ///     is idempotent — it rebuilds the list from what is on disk rather than appending.
    ///     </para>
    ///     <para>
    ///     LAYOUTS ARE FILED BY ROOM AND THEN BY SIZE:
    ///     <c>Prop_Placement/&lt;Room&gt;/&lt;cellsX&gt;x&lt;cellsZ&gt;/&lt;Name&gt;.prefab</c>. The ROOM is the
    ///     folder directly under the root, and it is what selects which <c>RoomType</c> a layout is offered
    ///     to — so adding a kitchen layout is a matter of building the prefab into
    ///     <c>Prop_Placement/Kitchen/…</c> and re-running this, with no code change and no list to edit.
    ///     The size level is organisational: <see cref="RoomLayoutSet.cellsX"/> remains the authority on
    ///     what a layout fits, so a prefab filed in the wrong size folder is still offered correctly.
    ///     </para>
    /// </remarks>
    public static class RoomLayoutSetup
    {
        private const string RoomSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

        /// <summary>Root of the layout tree: one folder per room type beneath it.</summary>
        private const string LayoutRoot = "Assets/02_Shared/Prefabs/Prop_Placement";

        /// <summary>Menu entry for a human.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Wire Room Layouts Into RoomSettings", priority = -497)]
        private static void WireFromMenu()
        {
            var summary = Wire();
            EditorUtility.DisplayDialog("Wire Room Layouts", summary, "OK");
        }

        /// <summary>Rebuilds <see cref="RoomSettings.LayoutSets"/> from the layout tree. Returns a summary.</summary>
        public static string Wire()
        {
            var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);
            if (settings == null)
                return "No RoomSettings at " + RoomSettingsPath;

            if (!AssetDatabase.IsValidFolder(LayoutRoot))
                return "No layout root at " + LayoutRoot;

            var found = new List<RoomLayoutSet>(8);
            var rejected = new List<string>(4);
            var roomTypes = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            // ONE scan of the tree, not one per room type: the room is read off each prefab's own folder
            // path, which also means a new room type needs no change here.
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { LayoutRoot }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                var set = prefab.GetComponent<RoomLayoutSet>();
                if (set == null)
                    continue;

                var roomType = RoomTypeOf(path);
                if (string.IsNullOrEmpty(roomType))
                {
                    rejected.Add($"{prefab.name} (not under a room-type folder)");
                    continue;
                }

                // BOTH SHAPES ARE KEPT, for different reasons. A square footprint can be rotated onto
                // whichever wall the doorway is in, so one prefab serves all four walls. A rectangular
                // footprint cannot be rotated, but is still placed unrotated when it matches a room
                // EXACTLY — which is how the common 1x2-cell (3x6 m) bathroom gets dressed at all.
                roomTypes.Add(roomType);
                found.Add(set);
            }

            settings.LayoutSets = PatchLayoutSets(settings.LayoutSets, found);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            var sb = new StringBuilder();
            sb.AppendLine($"Wired {found.Count} layout(s) into RoomSettings.LayoutSets " +
                          $"across {roomTypes.Count} room type(s):");

            foreach (var set in found)
                sb.AppendLine($"  {set.name} — {set.variantLabel}, {set.cellsX}x{set.cellsZ} cells" +
                              $", authoredDoorWall={set.authoredDoorWall}");

            if (rejected.Count > 0)
            {
                sb.AppendLine($"Skipped {rejected.Count} layout(s):");
                foreach (var r in rejected)
                    sb.AppendLine("  " + r);
            }

            var summary = sb.ToString();
            Debug.Log("[RoomLayoutSetup]\n" + summary);
            return summary;
        }

        /// <summary>
        ///     The <c>RoomType</c> name a layout path belongs to — the folder directly under the root.
        /// </summary>
        /// <remarks>
        ///     A layout filed deeper, as <c>Bathroom/3x3/BathroomLayout_A.prefab</c>, still resolves to
        ///     <c>Bathroom</c>: the room is the FIRST segment, and the size folders below it are free-form.
        /// </remarks>
        public static string RoomTypeOf(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith(LayoutRoot + "/", System.StringComparison.Ordinal))
                return null;

            var rest = assetPath.Substring(LayoutRoot.Length + 1);
            var slash = rest.IndexOf('/');
            return slash <= 0 ? null : rest.Substring(0, slash);
        }

        /// <summary>
        ///     Merges the layouts found on disk into the existing array, dropping entries whose asset is
        ///     gone and keeping the rest.
        /// </summary>
        /// <remarks>
        ///     A rebuild rather than an append, so deleting a layout prefab actually removes it from the
        ///     list instead of leaving a dangling reference the generator would keep trying to place.
        /// </remarks>
        private static RoomLayoutSet[] PatchLayoutSets(RoomLayoutSet[] existing, List<RoomLayoutSet> found)
        {
            var merged = new List<RoomLayoutSet>(found.Count + (existing?.Length ?? 0));
            var seen = new HashSet<RoomLayoutSet>();

            for (var i = 0; i < found.Count; i++)
                if (seen.Add(found[i]))
                    merged.Add(found[i]);

            // Anything already wired that lives OUTSIDE the layout tree is preserved: it was put there
            // deliberately, and silently dropping it would be the same class of bug as the dangling entry
            // this method exists to remove.
            if (existing != null)
                for (var i = 0; i < existing.Length; i++)
                {
                    var set = existing[i];
                    if (set == null || seen.Contains(set))
                        continue;

                    var path = AssetDatabase.GetAssetPath(set);
                    if (!string.IsNullOrEmpty(path) && path.StartsWith(LayoutRoot + "/", System.StringComparison.Ordinal))
                        continue;

                    seen.Add(set);
                    merged.Add(set);
                }

            return merged.ToArray();
        }
    }
}
#endif
