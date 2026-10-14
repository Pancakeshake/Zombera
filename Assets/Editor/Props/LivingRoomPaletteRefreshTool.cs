#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Re-measures the LivingRoom palette IN PLACE, so its entries carry the folder's current prefab names
    ///     and current geometry without losing a single editorial decision.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. The LivingRoom folder was renamed to the <c>Kind_SIZExSIZExSIZE_Colour</c> scheme —
    ///     <c>Sofa38 Variant</c> became <c>Left_Corner_082x082x071_White</c> and so on — and a rename does not
    ///     touch the palette. A palette entry is a claim about a prefab keyed by GUID, and the placement tool
    ///     resolves GUID FIRST, so every room still dressed correctly and nothing looked wrong. But the NAME
    ///     kept in the entry is what every name-based rule matches against, so the whole palette was silently
    ///     reading as its old self: the modular pieces were indistinguishable from the loose sofas, and
    ///     <c>Sofa38</c> was a name no file in the project answers to any more.
    ///     </para>
    ///     <para>
    ///     THE RE-MEASURE IS SAFE, AND THAT IS NOT AN ASSUMPTION. <see cref="RoomPropMeasure.MeasureFolder" />
    ///     carries <c>role</c>, <c>enabled</c>, <c>sourceFolder</c>, <c>mountHeight</c>, <c>wallBacked</c>,
    ///     <c>frontIsNegativeZ</c> and <c>freestanding</c> across by GUID, because none of them can be
    ///     recovered from a bound. Those are exactly the fields that were hand-settled here — the 58 Seating
    ///     entries at <c>frontIsNegativeZ: 1</c> above all — so a re-measure refreshes the name and the
    ///     numbers and leaves the decisions alone. The report proves it by counting them either side.
    ///     </para>
    ///     <para>
    ///     ONLY <c>entries</c> IS REPLACED. The palette's own fields — its folder, its required roles, its two
    ///     socket-driven child rules, its clearances — are not entries and are not touched.
    ///     </para>
    /// </remarks>
    public static class LivingRoomPaletteRefreshTool
    {
        private const string PalettePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/LivingRoom_RoomPropPalette.asset";

        /// <summary>The prefixes the report counts, so a rename that missed a piece is visible.</summary>
        private static readonly string[] Kinds =
        {
            "Armchair", "2+Seater", "3+Seater", "Ottoman",
            "RunPiece", "Left_Corner", "Right_Corner", "Left_End", "Right_End",
            "Cushion", "Table", "TV_", "Bookcase",
        };

        /// <summary>
        ///     Kinds whose prefab NAME settles what they are, so the entry can be asserted rather than trusted.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE RE-ASSERT HALF OF A RE-MEASURE, and it is not belt-and-braces — it repairs a live
        ///     defect. <c>RoomPropMeasure</c> carries the editorial fields across BY GUID, so a piece whose file
        ///     was DELETED AND REBUILT comes back with a new GUID and the measurer's guesses instead: measured
        ///     here, the rebuilt <c>Right_Corner_082x082x071_White</c> arrived as role 11 (Accessory) with
        ///     <c>frontIsNegativeZ</c> clear, which is a corner sofa filed as wall clutter and turned to face the
        ///     plaster. A name is the one thing a rebuild cannot change, so it is the thing to assert from.
        /// </remarks>
        private static readonly string[] SeatingKinds =
        {
            "Armchair", "2+Seater", "3+Seater", "Ottoman",
            "RunPiece", "Left_Corner", "Right_Corner", "Left_End", "Right_End",
        };

        public static string Queue() =>
            EditorJobQueue.TryBegin("refresh living room palette", Job, out var error) ? null : error;

        private static EditorJobResult Job() => EditorJobResult.Success(Apply());

        [MenuItem(MenuPaths.WorldProps + "Refresh Living Room Palette", priority = -874)]
        private static void RunFromMenu() => Debug.Log(Apply());

        public static string Apply()
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            if (palette == null)
                return $"no palette at {PalettePath}";

            var before = Snapshot(palette.entries);
            var children = palette.children?.Count ?? 0;
            var required = palette.requiredRoles ?? string.Empty;

            var problems = new List<string>(16);
            var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
            var asserted = AssertSeating(measured);

            palette.entries = measured;
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            var report = Compose(before, reread, children, required, problems, asserted);
            File.WriteAllText("artifacts/livingroom-palette-refresh.txt", report);
            return $"wrote artifacts/livingroom-palette-refresh.txt ({reread?.entries?.Count ?? 0} entries, " +
                   $"{asserted.Count} re-asserted)";
        }

        /// <summary>Puts every known seating kind back to Seating, facing the room, clear of the wall.</summary>
        /// <remarks>
        ///     Only a row that actually CHANGED is reported, so a healthy run says "0 re-asserted" rather than
        ///     listing 58 pieces every time — a report that is always long is a report nobody reads.
        /// </remarks>
        private static List<string> AssertSeating(List<RoomPropPaletteEntry> entries)
        {
            var changes = new List<string>(4);
            if (entries == null)
                return changes;

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || !StartsAny(e.prefabName, SeatingKinds))
                    continue;

                var was = $"{e.role} fz={(e.frontIsNegativeZ ? 1 : 0)} fs={(e.freestanding ? 1 : 0)}";
                var changed = e.role != RoomPropRole.Seating || !e.frontIsNegativeZ || !e.freestanding;

                e.role = RoomPropRole.Seating;
                e.frontIsNegativeZ = true;
                e.freestanding = true;

                if (changed)
                    changes.Add($"{e.prefabName}: {was} -> Seating fz=1 fs=1");
            }

            return changes;
        }

        private static bool StartsAny(string name, string[] prefixes)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            for (var i = 0; i < prefixes.Length; i++)
                if (name.StartsWith(prefixes[i], System.StringComparison.Ordinal))
                    return true;

            return false;
        }

        /// <summary>One entry's name and facing before the re-measure, so the report can count either side.</summary>
        private readonly struct Prior
        {
            public readonly string Name;
            public readonly bool FacingFront;

            public Prior(string name, bool facingFront)
            {
                Name = name;
                FacingFront = facingFront;
            }
        }

        /// <summary>What the entries said before the re-measure, keyed by GUID so a rename cannot hide a row.</summary>
        private static Dictionary<string, Prior> Snapshot(List<RoomPropPaletteEntry> entries)
        {
            var map = new Dictionary<string, Prior>(128);
            if (entries == null)
                return map;

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e != null && !string.IsNullOrEmpty(e.guid))
                    map[e.guid] = new Prior(e.prefabName, e.frontIsNegativeZ);
            }

            return map;
        }

        private static string Compose(
            Dictionary<string, Prior> before, RoomPropPalette after, int children, string required,
            List<string> problems, List<string> asserted)
        {
            var report = new StringBuilder(4096);
            var entries = after?.entries ?? new List<RoomPropPaletteEntry>();

            var renamed = 0;
            var relieved = 0;
            var facingBefore = 0;
            var facing = 0;
            var gone = 0;

            foreach (var prior in before.Values)
                if (prior.FacingFront)
                    facingBefore++;

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null)
                    continue;

                if (e.frontIsNegativeZ)
                    facing++;

                if (!before.TryGetValue(e.guid, out var was))
                {
                    gone++;
                    continue;
                }

                if (!was.FacingFront && e.frontIsNegativeZ)
                    relieved++;

                if (!string.Equals(was.Name, e.prefabName, System.StringComparison.Ordinal))
                    renamed++;
            }

            report.AppendLine($"[LivingRoomPaletteRefreshTool] {before.Count} entry(ies) before, " +
                              $"{entries.Count} after; {renamed} renamed, {gone} new.");

            report.AppendLine($"  requiredRoles '{required}' -> '{after?.requiredRoles}'   " +
                              $"children {children} -> {after?.children?.Count ?? 0}");

            // THE FIELD THAT HAD TO SURVIVE. A re-measure that dropped this would face every sofa at the wall,
            // and no clearance check in the project can see that.
            report.AppendLine($"  frontIsNegativeZ: {facingBefore} before -> {facing} now " +
                              $"({relieved} gained, {facingBefore + relieved - facing} lost)");

            report.AppendLine();
            report.AppendLine("  kind counts now:");
            for (var k = 0; k < Kinds.Length; k++)
                report.AppendLine($"    {Kinds[k],-14} {Count(entries, Kinds[k])}");

            report.AppendLine();
            report.AppendLine($"  {asserted.Count} seating row(s) re-asserted:");
            for (var i = 0; i < asserted.Count; i++)
                report.AppendLine($"    {asserted[i]}");

            report.AppendLine();
            if (problems != null && problems.Count > 0)
            {
                report.AppendLine($"  {problems.Count} measurement note(s):");
                for (var i = 0; i < problems.Count; i++)
                    report.AppendLine($"    {problems[i]}");
            }
            else
            {
                report.AppendLine("  no measurement problems.");
            }

            return report.ToString();
        }

        private static int Count(List<RoomPropPaletteEntry> entries, string prefix)
        {
            var n = 0;
            for (var i = 0; i < entries.Count; i++)
                if (entries[i] != null &&
                    entries[i].prefabName.StartsWith(prefix, System.StringComparison.Ordinal))
                    n++;

            return n;
        }
    }
}
#endif
