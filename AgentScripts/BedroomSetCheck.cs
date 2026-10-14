// Checks the MAIN BEDROOM SET: a large bed, one or two bedside pieces, a dresser, a tallboy, and a wardrobe or
// armoire — plus the budget, and that none of it is kids furniture.
//
// "At least one bedside" is the stated floor; a bed with an edge against a wall legitimately gets one, so the check
// reports the split rather than demanding two everywhere.
//
// Read-only. Writes artifacts/bedroom-set.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomSetCheck
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-set.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! no palette";

        sb.AppendLine("== MAIN BEDROOM SET ==");
        sb.AppendLine("want: large bed, 1-2 bedside, dresser, tallboy, wardrobe|armoire; none of it kids furniture");
        sb.AppendLine();

        var rooms = 0;
        var complete = 0;
        var missingBed = 0;
        var missingBedside = 0;
        var missingDresser = 0;
        var missingTallboy = 0;
        var missingWardrobe = 0;
        var kidsPieces = 0;
        var overBudget = 0;

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
                continue;

            // The main bedroom is the largest, which is the rule the tool uses.
            RoomScan.RoomCandidate main = null;
            var bestArea = 0f;
            foreach (var room in session.Rooms)
            {
                if (room.RoomName == null ||
                    !room.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var area = room.Interior.width * room.Interior.height;
                if (main != null && area <= bestArea)
                    continue;

                main = room;
                bestArea = area;
            }

            if (main == null)
                continue;

            sb.AppendLine($"=== {name} / {main.Label} {main.Interior.width:F2} x {main.Interior.height:F2} m ===");

            for (var seed = 0; seed < 8; seed++)
            {
                var result = RoomPropPlacementTool.Place(session, main, palette, true, seed);
                if (!result.Ok)
                {
                    sb.AppendLine($"    seed {seed}: EMPTY — {result.Reason}");
                    continue;
                }

                var folder = RoomPropPlacementTool.FindRoomFolder(session, main);
                if (folder == null)
                    continue;

                rooms++;

                var bed = 0;
                var bedsides = 0;
                var dressers = 0;
                var tallboys = 0;
                var wardrobes = 0;
                var kids = 0;

                for (var i = 0; i < folder.childCount; i++)
                {
                    var n = folder.GetChild(i).name;

                    if (n.StartsWith("Kids_", System.StringComparison.Ordinal)) kids++;
                    if (n.StartsWith("Bed_Large", System.StringComparison.Ordinal)) bed++;
                    if (n.StartsWith("Lowboy", System.StringComparison.Ordinal)) bedsides++;
                    if (n.StartsWith("Dresser", System.StringComparison.Ordinal)) dressers++;
                    if (n.StartsWith("Tallboy", System.StringComparison.Ordinal)) tallboys++;
                    if (n.StartsWith("Wardrobe", System.StringComparison.Ordinal) ||
                        n.StartsWith("Armoire", System.StringComparison.Ordinal)) wardrobes++;
                }

                var ok = bed >= 1 && bedsides >= 1 && dressers >= 1 && tallboys >= 1 && wardrobes >= 1 && kids == 0;
                if (ok) complete++;
                if (bed < 1) missingBed++;
                if (bedsides < 1) missingBedside++;
                if (dressers < 1) missingDresser++;
                if (tallboys < 1) missingTallboy++;
                if (wardrobes < 1) missingWardrobe++;
                kidsPieces += kids;
                if (folder.childCount > 7) overBudget++;

                sb.AppendLine($"    seed {seed}: {folder.childCount} props  bed={bed} bedside={bedsides} " +
                              $"dresser={dressers} tallboy={tallboys} wardrobe={wardrobes} kids={kids}" +
                              $"{(ok ? "   OK" : "   <<< incomplete")}");
            }

            sb.AppendLine();
        }

        sb.AppendLine($"main bedrooms checked      : {rooms}");
        sb.AppendLine($"  complete set             : {complete}");
        sb.AppendLine($"  missing a large bed      : {missingBed}");
        sb.AppendLine($"  missing any bedside      : {missingBedside}");
        sb.AppendLine($"  missing a dresser        : {missingDresser}");
        sb.AppendLine($"  missing a tallboy        : {missingTallboy}");
        sb.AppendLine($"  missing a wardrobe/armoire: {missingWardrobe}");
        sb.AppendLine($"kids pieces in a main room : {kidsPieces}");
        sb.AppendLine($"over the 7 budget          : {overBudget}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }
}
