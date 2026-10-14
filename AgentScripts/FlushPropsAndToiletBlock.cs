// Two fixes the user asked for.
//
// 1. PROPS FLUSH TO THE WALL. Every prop was being held 0.020 m off the plaster — that is `wallBackGap`, a scalar
//    on each palette, and it was doing exactly what it says. Set to 2 mm: visually flush, and it keeps the prop's
//    back face off the wall's face so the two coplanar surfaces cannot z-fight. Zero would honour "touching" more
//    literally and is one number away if the 2 mm is visible.
//
// 2. A 1 m BLOCK IN FRONT OF THE TOILET. The clearance was already implemented — `FixtureFrontClearance` reserves
//    the floor ahead of any Sanitary fixture, and every phase tests it through `ClashesWithAny`. What it could not
//    reach is the REQUIRED set, which lays its modules along a wall run from an anchor and never consults the clash
//    test at all. In the bathroom the required roles were `Bathing,Sanitary`, so the BATH was the piece placed in
//    front of the toilet, by the one path the clearance cannot see.
//
//    THE FIX IS TO STOP REQUIRING `Bathing`. Both the bath and the shower are already named preferred groups on
//    this palette, and a preferred group goes through `ClashesWithAny` like everything else — so the piece that
//    stands in front of a toilet is now tested against it. The required role `Bathing` was also redundant: it
//    seated ONE of the two, and the groups are what produced both. `Sanitary` stays required, so a bathroom that
//    cannot seat a toilet is still refused rather than half-dressed.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FlushPropsAndToiletBlock
{
    private const string PropsFolder = "Assets/02_Shared/ScriptableObjects/Buildings/Props";
    private const string BathroomPalettePath = PropsFolder + "/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/flush-and-toilet-block.txt";

    /// <summary>Gap between a wall-backed prop's back and the wall face, in metres.</summary>
    private const float Flush = 0.002f;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("== FLUSH PROPS + TOILET BLOCK ==");
        sb.AppendLine();

        // ── 1. EVERY ROOM PALETTE, NOT JUST THE BATHROOM ──────────────────────────────────────────────────────
        sb.AppendLine($"{"palette",-34} {"wallBackGap was",16} -> now");
        sb.AppendLine(new string('-', 70));

        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette", new[] { PropsFolder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette == null)
                continue;

            var was = palette.wallBackGap;
            if (Mathf.Abs(was - Flush) < 0.0005f)
                continue;

            palette.wallBackGap = Flush;
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssetIfDirty(palette);

            sb.AppendLine($"{palette.name,-34} {was,16:F3} -> {Flush:F3}");
        }

        AssetDatabase.Refresh();
        sb.AppendLine();

        // ── 2. THE BATHROOM'S REQUIRED ROLES ──────────────────────────────────────────────────────────────────
        var bathroom = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(BathroomPalettePath);
        if (bathroom == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine($"bathroom requiredRoles was '{bathroom.requiredRoles}'");
        bathroom.requiredRoles = "Sanitary";
        EditorUtility.SetDirty(bathroom);
        AssetDatabase.SaveAssetIfDirty(bathroom);
        AssetDatabase.Refresh();

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(BathroomPalettePath);
        sb.AppendLine($"bathroom requiredRoles now '{reread.requiredRoles}'");
        sb.AppendLine($"groups parsed: {reread.BuildPreferredGroups().Count}");

        foreach (var group in reread.BuildPreferredGroups())
            sb.AppendLine($"    {group.Role,-10} {string.Join("|", group.Prefixes),-22} " +
                          $"min={group.MinCount} max={group.MaxCount}");

        sb.AppendLine();

        // ── READ BACK ─────────────────────────────────────────────────────────────────────────────────────────
        var problems = reread.Validate();
        sb.AppendLine($"bathroom validation : {(problems.Count == 0 ? "clean" : string.Join(" | ", problems))}");
        sb.AppendLine($"bathroom wallBackGap: {reread.wallBackGap:F3}");

        foreach (var note in reread.Notes)
            sb.AppendLine($"note                : {note}");

        Write(sb);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
