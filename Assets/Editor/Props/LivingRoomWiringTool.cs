#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Wires the living room palette to the sockets the socket authoring pass writes, and corrects every
    ///     sofa's front datum.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IT IS A JOB, NOT A MENU ACTION, because it rewrites a serialized asset and then re-reads it: measured,
    ///     the same work through a tool call came back as <c>Main thread operation timed out after 30000ms</c>
    ///     and wrote nothing at all.
    ///     </para>
    ///     <para>
    ///     TWO CHANGES, AND THE SECOND IS A DEFECT FOUND WHILE MAKING THE FIRST.
    ///     <list type="number">
    ///     <item><description>CHILDREN CONNECT BY SOCKET. The palette already spawned a cushion on every seat at
    ///     an authored height of 0.45 m — a number somebody typed. The sockets replace it: a television connects
    ///     to a table's <c>SnapSocket_Top</c>, and a cushion to each of a sofa's <c>SnapSocket_Seat</c>
    ///     sockets.</description></item>
    ///     <item><description>EVERY SOFA IN THIS PACK IS STORED BACK-TO-FRONT. <c>frontIsNegativeZ</c> decides
    ///     which end of a prop goes against the wall, and all 58 Seating entries ship with it CLEAR while the
    ///     geometry says the opposite: a sofa's backrest is on local +Z and its seat runs out to −Z. Confirmed on
    ///     a plan view with the two Z ends labelled in red and green, where the backrest strip is unambiguously
    ///     at +Z, and independently by the seat plan, which found the tall end at +Z on 51 of 51 pieces. Nothing
    ///     noticed while a living room placed ONE sofa in the middle of the floor; it matters as soon as seating
    ///     is arranged against the television.</description></item>
    ///     </list>
    ///     </para>
    /// </remarks>
    public static class LivingRoomWiringTool
    {
        private const string PalettePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/LivingRoom_RoomPropPalette.asset";

        private const string TvPrefab = "TV_159x033x086_Grey";

        /// <summary>
        ///     The seat pad, by its FILE name — which carries the variant suffix the pack uses.
        /// </summary>
        /// <remarks>
        ///     THE SUFFIX IS NOT COSMETIC. The palette shipped this rule as <c>Cushion01</c>, and the log from a
        ///     real placement run says what that resolves to: <c>Missing child prefab 'Cushion01' for 'Sofa49
        ///     Variant'</c>, once per seat, forever. The prefabs in this folder are named <c>Cushion01
        ///     Variant.prefab</c> and the resolver matches the file name, so the rule had been silently placing
        ///     no cushion at all.
        /// </remarks>
        private const string CushionPrefab = "Cushion01 Variant";

        public static string Queue() =>
            EditorJobQueue.TryBegin("wire living room palette", Job, out var error) ? null : error;

        private static EditorJobResult Job()
        {
            var text = Apply();
            return text.StartsWith("!!", System.StringComparison.Ordinal)
                ? EditorJobResult.Failure(text)
                : EditorJobResult.Success(text);
        }

        [MenuItem(MenuPaths.WorldProps + "Wire Living Room Sockets", priority = -878)]
        private static void WireFromMenu()
        {
            Debug.Log(Apply());
        }

        public static string Apply()
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            if (palette == null)
                return $"!! '{PalettePath}' did not load.";

            var report = new StringBuilder(4096);
            WriteChildren(palette, report);

            // The television is not a wall prop of its own: it rides on the table, which is what carries it to a
            // wall. It is deliberately NOT added to requiredRoles, because a required role is asked to find a
            // wall run of its own and a child has none.
            palette.requiredRoles = "Seating,Table";

            var flipped = FlipSeatingFronts(palette);

            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssetIfDirty(palette);

            report.Insert(0, $"[LivingRoomWiringTool] {flipped} seating entries turned front-to-minus-Z.\n");
            report.AppendLine($"requiredRoles = '{palette.requiredRoles}'");

            // RE-READ RATHER THAN TRUST THE OBJECT JUST WRITTEN. A palette is a serialized asset and this project
            // has already had one edit silently revert; the only honest check is to load it again and report what
            // came back.
            AssetDatabase.ImportAsset(PalettePath, ImportAssetOptions.ForceUpdate);
            var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);

            report.AppendLine($"RE-READ: {reloaded.children.Count} child rule(s), " +
                              $"'{reloaded.requiredRoles}', " +
                              $"{CountFlipped(reloaded)} of {reloaded.entries.Count} entries at flag 1");

            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/livingroom-wiring.txt", report.ToString());
            return $"wrote artifacts/livingroom-wiring.txt ({report.Length} chars)";
        }

        private static void WriteChildren(RoomPropPalette palette, StringBuilder report)
        {
            palette.children = new List<RoomPropPaletteChild>
            {
                new()
                {
                    parentPrefab = string.Empty,
                    parentRole = "Table",
                    prefabName = TvPrefab,
                    parentSocket = PropSnapSockets.SocketTop,
                    childSocket = PropSnapSockets.SocketBase,
                    height = 0f,
                },
                new()
                {
                    parentPrefab = string.Empty,
                    parentRole = "Seating",
                    prefabName = CushionPrefab,
                    parentSocket = PropSnapSockets.SocketSeat,
                    childSocket = PropSnapSockets.SocketBack,
                    height = 0f,
                },
            };

            report.AppendLine("child rules:");
            foreach (var child in palette.children)
                report.AppendLine($"  {child.parentRole,-8} -> {child.prefabName,-22} " +
                                  $"{child.parentSocket} onto {child.childSocket}");
        }

        /// <summary>Turns every Seating entry through 180 degrees, because its backrest is on local +Z.</summary>
        private static int FlipSeatingFronts(RoomPropPalette palette)
        {
            var flipped = 0;

            for (var i = 0; i < palette.entries.Count; i++)
            {
                var entry = palette.entries[i];
                if (entry == null || entry.role != RoomPropRole.Seating || entry.frontIsNegativeZ)
                    continue;

                entry.frontIsNegativeZ = true;
                flipped++;
            }

            return flipped;
        }

        private static int CountFlipped(RoomPropPalette palette)
        {
            var count = 0;
            for (var i = 0; i < palette.entries.Count; i++)
                if (palette.entries[i] != null && palette.entries[i].frontIsNegativeZ)
                    count++;

            return count;
        }
    }
}
#endif
