// Wires up HALLWAY props the way the bedroom is wired up: a palette of its own, a prop budget, named pieces, and
// the same placement logic the bedroom goes through.
//
// WHY THERE WAS NOTHING BEFORE. Every house audit reported `Hallway ... (no palette)` — the 12 hallway props exist
// in `Props_Per_Room/Hallway` and no palette named the folder, so `RoomPropPlacementTool` had nothing to dress a
// hallway from and skipped it. The room type was never wired, not badly wired.
//
// THREE THINGS THIS DELIBERATELY DOES DIFFERENTLY FROM THE BEDROOM, each for a reason the measurements give:
//
//   NO DOOR-WALL RESERVATION. A hallway is MOSTLY DOORS — a 2.9 x 2.9 m one has a door on three of its four walls.
//   `avoidDoorWalls` reserves a wall whose doorway leaves it too short to stand anything against, so in a hallway
//   it reserves nearly every wall and `TryPack` then refuses the room outright: the hallway would come out emptier
//   than it is now. The doorway's own 0.7 m band and the 0.25 m front guard already keep the openings clear, and
//   those subtract a stretch rather than condemn a wall.
//
//   A BOOKCASE IS THE REQUIRED PIECE, NOT A DRESSER. The required set is the one thing that must seat or the room
//   is left bare, so it has to be the piece most likely to fit. The dressers here run 1.57-2.08 m of wall and the
//   bookcases 1.12-1.13 m, so requiring a dresser would refuse a small hallway that could comfortably hold a
//   bookcase. The dresser is asked for as a named group instead, which is guaranteed when there is room and
//   declined without emptying the room when there is not — the same middle ground the bedroom's tallboy uses.
//
//   A LOW BUDGET. Three pieces. The bedroom's seven suits a 5.9 x 5.8 m room; a hallway is 3 x 3 m with a door on
//   most walls, and seven storage pieces in it would read as a stockroom. There is no filler role either: a row of
//   dressers down a hall is not what a hall is.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class WireHallwayPalette
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Hallway";
    private const string PaletteFolder = "Assets/02_Shared/ScriptableObjects/Buildings/Props";
    private const string PalettePath = PaletteFolder + "/Hallway_RoomPropPalette.asset";
    private const string OutputPattern = "Assets/02_Shared/Prefabs/Prop_Placement/{room}/{size}";
    private const string OutFile = "artifacts/hallway-palette-setup.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("== HALLWAY PALETTE SETUP ==");
        sb.AppendLine();

        var renamed = StripCopySuffixes(sb);
        sb.AppendLine($"prefab names cleaned of a copy suffix: {renamed}");
        sb.AppendLine();

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            palette = ScriptableObject.CreateInstance<RoomPropPalette>();
            AssetDatabase.CreateAsset(palette, PalettePath);
            sb.AppendLine($"created {PalettePath}");
        }
        else
        {
            sb.AppendLine($"found existing {PalettePath}");
        }

        palette.roomTypeName = "Hallway";
        palette.roomPropFolder = Folder;
        palette.outputFolderPattern = OutputPattern;
        palette.entries ??= new List<RoomPropPaletteEntry>();

        // ── RE-MEASURE, so every number describes the prop that is actually on disk ───────────────────────────
        var problems = new List<string>(8);
        var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
        palette.entries.Clear();
        palette.entries.AddRange(measured);

        sb.AppendLine($"measured {measured.Count} prop(s) from {palette.roomPropFolder}");
        foreach (var problem in problems)
            sb.AppendLine($"    NOTE {problem}");

        foreach (var entry in palette.entries)
            sb.AppendLine($"    {entry.prefabName,-40} {entry.role,-10} run={entry.run:F3} " +
                          $"protrusion={entry.protrusion:F3} mounted={entry.mountHeight:F2}");

        sb.AppendLine();

        // ── THE BEDROOM'S SHAPE, SIZED FOR A HALL ─────────────────────────────────────────────────────────────
        palette.requiredRoles = "Casegood";
        palette.optionalRoles = "Storage";
        palette.fillRoles = string.Empty;
        palette.propBudget = 3;
        palette.maxAccessories = 1;
        palette.avoidDoorWalls = false;
        palette.doorBand = 0.7f;
        palette.windowBand = 0.7f;
        palette.moduleGap = 0.10f;
        palette.endInset = 0.05f;
        palette.wallBackGap = 0.02f;
        palette.freestandingGap = 0.05f;

        // The named piece: a dresser, guaranteed when a wall can take one. Same mechanism the bedroom's tallboy and
        // wardrobe use, and matched by name prefix so a dresser added to the folder later joins the group.
        palette.preferredGroups = "Storage:Dresser";

        // No bedside pair and no attachment: a hallway has no bed to flank and no fixture that needs something
        // beside it, and inventing one would put the bedroom's furniture rules on a corridor.
        palette.bedsidePrefix = string.Empty;
        palette.bedsideAnchorPrefix = string.Empty;
        palette.attachments = new List<RoomPropPaletteAttachment>();
        palette.children = new List<RoomPropPaletteChild>();

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        // ── READ BACK, because a write and a correct asset are two different claims ───────────────────────────
        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine("read back:");
        sb.AppendLine($"    roomTypeName    : {reread.roomTypeName}");
        sb.AppendLine($"    roomPropFolder  : {reread.roomPropFolder}");
        sb.AppendLine($"    entries         : {reread.entries.Count}");
        sb.AppendLine($"    requiredRoles   : {reread.requiredRoles}");
        sb.AppendLine($"    optionalRoles   : {reread.optionalRoles}");
        sb.AppendLine($"    fillRoles       : '{reread.fillRoles}'");
        sb.AppendLine($"    propBudget      : {reread.propBudget}");
        sb.AppendLine($"    avoidDoorWalls  : {reread.avoidDoorWalls}");
        sb.AppendLine($"    preferredGroups : {reread.preferredGroups}");
        sb.AppendLine($"    groups parsed   : {reread.BuildPreferredGroups().Count}");

        var validation = reread.Validate();
        sb.AppendLine($"    validation      : {(validation.Count == 0 ? "clean" : string.Join(" | ", validation))}");
        foreach (var note in reread.Notes)
            sb.AppendLine($"    note            : {note}");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>
    ///     Removes the trailing <c> N</c> a duplicated asset carries, which is residue rather than a name.
    /// </summary>
    /// <remarks>
    ///     A COLLISION IS CHECKED FOR RATHER THAN ASSUMED AWAY. Stripping a suffix can only be right while the name
    ///     it produces is free, and a rename that fails half way through would leave the folder with two props
    ///     that cannot be told apart — so each one is only renamed once its target is confirmed free.
    /// </remarks>
    private static int StripCopySuffixes(StringBuilder sb)
    {
        var renamed = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            var end = name.Length;
            while (end > 0 && char.IsDigit(name[end - 1]))
                end--;

            if (end == name.Length || end == 0 || name[end - 1] != ' ')
                continue;

            var trimmed = name.Substring(0, end - 1);
            if (trimmed.Length == 0 || File.Exists($"{Folder}/{trimmed}.prefab"))
            {
                sb.AppendLine($"    leaving '{name}' alone — '{trimmed}' is not free");
                continue;
            }

            var error = AssetDatabase.RenameAsset(path, trimmed);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"    !! {name} -> {trimmed}: {error}");
                continue;
            }

            sb.AppendLine($"    {name} -> {trimmed}");
            renamed++;
        }

        if (renamed > 0)
            AssetDatabase.Refresh();

        return renamed;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
