// REBUILDS the kitchen palette by MEASURING the prefabs with the engine's own code, after a hand edit corrupted
// the asset file. The measurements are not recoverable from the file, so they are re-derived: RoomPropMeasure
// reads each prefab's bounds and returns every field the palette stores.
//
// RUN:  unity command run_script --file AgentScripts\RebuildKitchenPalette.cs --entry RebuildKitchenPalette.Run --project-path A:\Zombera
// READ: artifacts/kitchen-palette-rebuild.txt
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RebuildKitchenPalette
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string KitchenFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "!! palette asset not found at " + PalettePath + "\n";

        sb.AppendLine("== REBUILD KITCHEN PALETTE ==");
        sb.AppendLine($"   before: entries={palette.entries?.Count ?? -1}");

        // existing: NULL, deliberately. Passing the corrupted list would carry its single entry's role forward
        // by GUID and leave the other 118 entries guessed; null measures all of them cleanly.
        var problems = new List<string>(16);
        var measured = RoomPropMeasure.MeasureFolder(KitchenFolder, null, problems);

        sb.AppendLine($"   measured {measured.Count} prefab(s) from {KitchenFolder}");
        foreach (var p in problems)
            sb.AppendLine($"   !! {p}");

        if (measured.Count == 0)
        {
            sb.AppendLine("   !! nothing measured — the folder or the prefabs are missing");
            return Write(sb);
        }

        // ── ROLES ────────────────────────────────────────────────────────────────────────────────────────
        // GuessRole has no rule that can tell a kitchen cabinet from a locker: it matches "cabinet" and files
        // all 70 of them as Storage. The mapping below is the correction, by family, and it is by NAME because
        // the pack names its families consistently.
        var histogram = new Dictionary<RoomPropRole, int>();

        for (var i = 0; i < measured.Count; i++)
        {
            var entry = measured[i];
            entry.role = RoleFor(entry.prefabName);

            // A DROP-IN BASIN IS NOT A WALL CUPBOARD, and nothing measured says so. Its geometry hangs BELOW its
            // origin — belowPivot 0.798, because the rim dips under the pivot — which is the same shape a wall
            // cupboard has at 0.630, and the mounting-height rule therefore files both as wall units. Measured:
            // Sink02 and Sink05 were hung on the wall and reported "has no Left socket", because a basin has no
            // run sockets at all. It is a child that drops into a cabinet's cutout, so it is marked freestanding
            // and kept out of every run.
            if (entry.prefabName != null &&
                entry.prefabName.StartsWith("Sink", System.StringComparison.OrdinalIgnoreCase))
                entry.freestanding = true;

            // FRONT DATUM: THE DEFAULT IS CORRECT FOR THESE CABINETS, AND THIS REBUILD SHOULD NOT TOUCH IT.
            //
            // frontIsNegativeZ is AUTHORED, not measured — MeasureOne never sets it, and CarrySeatingDecisions
            // exists precisely to preserve it across a re-measure. This rebuild passes existing: null, so it wrote
            // the default onto all 119 entries.
            //
            // IT WAS TEMPTING TO "FIX" THAT, AND DOING SO MADE THE KITCHEN WORSE. The kitchen shares the default
            // with the vanities and toilets the field was introduced for, and reading the palette's own run extents
            // (minAlongRun -0.418, maxAlongRun +0.0025) does suggest the front is the negative end. But the
            // measured result of setting it says otherwise: with the flag at 1 the run sits at yaw 0, facing +Z
            // INTO the wall and 0.38 m clear of it; at 0 it sits at yaw 180 facing the room, which is what the
            // room wants from a +Z wall.
            //
            // So it is left at the default deliberately, and the comment records WHY — the next person to notice
            // the run extents will reach for the same wrong fix.
            //
            // WHAT WAS ACTUALLY WRONG WAS THE SEATING, not the yaw: the run had to be seated on the wall by its
            // Back socket rather than chained by its Left alone. That is fixed in RoomPropPlacementTool.FittedRun.

            // The placer reads enabled and this is a rebuild, so anything the measurement produced is live.
            entry.enabled = true;

            histogram.TryGetValue(entry.role, out var n);
            histogram[entry.role] = n + 1;
        }

        palette.entries = measured;

        // ── THE FITTED-RUN SWITCH ─────────────────────────────────────────────────────────────────────────
        palette.requiredRoles = "Counter,Appliance,Storage";
        palette.optionalRoles = "Washing,Seating,Accessory";
        palette.fittedRun = true;
        palette.jointOverlap = -0.010f;
        palette.runDepth = 0.60f;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // ── VERIFY BY RELOADING, because in-memory success is not what got us here ────────────────────────
        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var usable = 0;
        if (reloaded?.entries != null)
            foreach (var e in reloaded.entries)
                if (e != null && e.IsUsable)
                    usable++;

        sb.AppendLine();
        sb.AppendLine("== after ==");
        sb.AppendLine($"   entries = {reloaded?.entries?.Count ?? -1}   usable = {usable}");
        sb.AppendLine($"   requiredRoles = {reloaded?.requiredRoles}");
        sb.AppendLine($"   fittedRun = {reloaded?.fittedRun}   jointOverlap = {reloaded?.jointOverlap}   " +
                      $"runDepth = {reloaded?.runDepth}");
        sb.AppendLine();
        sb.AppendLine("   roles:");
        foreach (var pair in histogram)
            sb.AppendLine($"     {pair.Key,-10} {pair.Value}");

        sb.AppendLine();
        sb.AppendLine("   floor-standing vs wall-mounted (the run may only use floor-standing):");
        var floor = 0;
        var wall = 0;
        if (reloaded?.entries != null)
            foreach (var e in reloaded.entries)
                if (e != null && e.belowPivot > 0.3f) wall++;
                else if (e != null) floor++;

        sb.AppendLine($"     floor {floor}   wall {wall}");

        var runnable = 0;
        if (reloaded?.entries != null)
            foreach (var e in reloaded.entries)
                if (e != null && e.role == RoomPropRole.Counter && e.belowPivot <= 0.3f && e.run > 0f &&
                    e.prefabName.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) < 0)
                    runnable++;

        sb.AppendLine($"     counters available to a straight run: {runnable}");

        return Write(sb);
    }

    /// <summary>The role a kitchen module should carry, by family name.</summary>
    private static RoomPropRole RoleFor(string prefabName)
    {
        var n = (prefabName ?? string.Empty).ToLowerInvariant();

        if (n.StartsWith("cabinet")) return RoomPropRole.Counter;
        if (n.StartsWith("refrigerator")) return RoomPropRole.Storage;
        if (n.StartsWith("kitchenoven") || n.StartsWith("microwaveoven") || n.StartsWith("gasstove"))
            return RoomPropRole.Appliance;
        if (n.StartsWith("sink")) return RoomPropRole.Washing;
        if (n.StartsWith("chair")) return RoomPropRole.Seating;
        if (n.StartsWith("kitchenexhaust")) return RoomPropRole.Accessory;
        if (n.Contains("island")) return RoomPropRole.Island;

        // Anything else keeps whatever the measurement guessed rather than being invented.
        return RoomPropMeasure.GuessRole(prefabName);
    }

    private static string Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-palette-rebuild.txt", sb.ToString());
        return sb.ToString();
    }
}
