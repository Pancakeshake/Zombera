// Proves the PLACEMENT ITSELF now varies: the door-style family, the fridge, the oven, the hob, the hood, the
// basin and the cupboard mixture are all drawn from the seed, not pinned to the first entry in the palette.
//
// Reported per placement: the family letter, the appliance prefab names as they landed in the room, and the
// shape. "One distinct value across N seeds" for any of them means that choice is still a constant.
//
// Read-only. Writes artifacts/kitchen-random-variety.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenRandomVariety
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
        "Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-random-variety.txt";

    private static readonly int[] Seeds = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out _);
        if (session == null) return "!! staging returned null";

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen"))
            {
                kitchen = r;
                break;
            }

        if (kitchen == null) return "!! no kitchen room";

        sb.AppendLine("== KITCHEN VARIETY ==");
        sb.AppendLine($"palette.randomiseLayout = {palette.randomiseLayout}, {Seeds.Length} seeds");
        sb.AppendLine();

        // EVERY DISTINCT VALUE EACH CHOICE TAKES, so a constant is visible without reading twelve rows.
        var families = new HashSet<string>();
        var fridges = new HashSet<string>();
        var ovens = new HashSet<string>();
        var hobs = new HashSet<string>();
        var hoods = new HashSet<string>();
        var basins = new HashSet<string>();
        var shapes = new HashSet<string>();
        var firstCabinets = new HashSet<string>();
        var rows = new List<string>(Seeds.Length);

        foreach (var seed in Seeds)
        {
            var result = RoomPropPlacementTool.Place(session, kitchen, palette, true, seed);
            if (!result.Ok)
            {
                rows.Add($"seed {seed,-2}: EMPTY — {result.Reason}");
                continue;
            }

            var folder = RoomPropPlacementTool.FindRoomFolder(session, kitchen);
            if (folder == null)
            {
                rows.Add($"seed {seed,-2}: no container");
                continue;
            }

            var names = new List<string>(folder.childCount);
            for (var i = 0; i < folder.childCount; i++)
                names.Add(folder.GetChild(i).name.Replace(" Variant", string.Empty));

            var family = FirstFamily(names);
            var fridge = First(names, "Refrigerator");
            var oven = First(names, "Oven");
            var hob = First(names, "GasStove");
            var hood = First(names, "Exhaust");
            var basin = First(names, "Sink0");
            var corner = names.Find(n => n.Contains("Corner"));

            families.Add(family);
            fridges.Add(fridge);
            ovens.Add(oven);
            hobs.Add(hob);
            hoods.Add(hood);
            basins.Add(basin);
            shapes.Add(corner == null ? "straight" : "L");
            firstCabinets.Add(First(names, "CabinetBase") + "|" + SecondCabinets(names));

            rows.Add($"seed {seed,-2}: family {family}  {(corner == null ? "straight" : "L       ")}  " +
                     $"fridge {fridge,-18} oven {oven,-18} hob {hob,-14} hood {hood,-19} basin {basin,-9} " +
                     $"cabinet run {Cabinets(names)}");
        }

        foreach (var row in rows)
            sb.AppendLine(row);

        sb.AppendLine();
        sb.AppendLine($"distinct door families : {families.Count}  [{string.Join(", ", families)}]");
        sb.AppendLine($"distinct fridges       : {fridges.Count}  [{string.Join(", ", fridges)}]");
        sb.AppendLine($"distinct ovens         : {ovens.Count}  [{string.Join(", ", ovens)}]");
        sb.AppendLine($"distinct hobs          : {hobs.Count}  [{string.Join(", ", hobs)}]");
        sb.AppendLine($"distinct hoods         : {hoods.Count}  [{string.Join(", ", hoods)}]");
        sb.AppendLine($"distinct basins        : {basins.Count}  [{string.Join(", ", basins)}]");
        sb.AppendLine($"distinct shapes        : {shapes.Count}  [{string.Join(", ", shapes)}]");
        sb.AppendLine($"distinct cabinet runs  : {firstCabinets.Count} of {Seeds.Length}");

        var constants = 0;
        if (families.Count <= 1) { sb.AppendLine("!! THE FAMILY IS STILL A CONSTANT"); constants++; }
        if (fridges.Count <= 1) { sb.AppendLine("!! THE FRIDGE IS STILL A CONSTANT"); constants++; }
        if (ovens.Count <= 1) { sb.AppendLine("!! THE OVEN IS STILL A CONSTANT"); constants++; }
        if (hobs.Count <= 1) { sb.AppendLine("!! THE HOB IS STILL A CONSTANT"); constants++; }
        if (hoods.Count <= 1) { sb.AppendLine("!! THE HOOD IS STILL A CONSTANT"); constants++; }
        if (basins.Count <= 1) { sb.AppendLine("!! THE BASIN IS STILL A CONSTANT"); constants++; }

        sb.AppendLine(constants == 0
            ? "every choice varies across the seeds"
            : $"{constants} choice(s) never vary");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static string FirstFamily(List<string> names)
    {
        foreach (var name in names)
        {
            // "CabinetBase_A01" -> "A"; the family is the letter before the piece number.
            var at = name.IndexOf("Cabinet", System.StringComparison.Ordinal);
            if (at < 0) continue;

            var rest = name.Substring(at);
            var underscore = rest.IndexOf('_');
            if (underscore < 0 || underscore + 1 >= rest.Length) continue;

            var letter = rest[underscore + 1];
            if (char.IsLetter(letter)) return letter.ToString();
        }

        return "?";
    }

    private static string First(List<string> names, string fragment)
    {
        foreach (var name in names)
            if (name.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return name;

        return "NONE";
    }

    /// <summary>The second cupboard in the container, to show the MIXTURE and not just the first piece.</summary>
    private static string SecondCabinets(List<string> names)
    {
        var seen = 0;
        foreach (var name in names)
        {
            if (name.IndexOf("CabinetBase", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            if (++seen == 2)
                return name;
        }

        return "-";
    }

    /// <summary>The run's base cabinets in container order, as compact digits — "1213" for A01, A02, A01, A03.</summary>
    private static string Cabinets(List<string> names)
    {
        var text = new StringBuilder(12);
        foreach (var name in names)
        {
            var at = name.IndexOf("CabinetBase", System.StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                continue;

            var tail = name.Substring(at);
            if (tail.Length < 2)
                continue;

            text.Append(char.IsDigit(tail[tail.Length - 1]) ? tail[tail.Length - 1] : 'S');
        }

        return text.Length == 0 ? "-" : text.ToString();
    }
}
