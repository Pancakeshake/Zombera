// Puts the bathroom's wall clutter where the user asked for it.
//
// THE SPEC, in their words: towel racks flat against the wall and "about 1-1.5 m up the wall"; the toilet-paper
// holder "at toilet height next to toilet".
//
// WHY THEY WERE NOT ON THE WALL AT ALL, which is the part worth recording. A wall-mounted prop is placed by three
// flags, and an accessory carrying the wrong ones is not mounted — it is put on the floor or in the middle of the
// room, which reads as "the wrong way round" rather than as "at the wrong height":
//
//     mountHeight > 0   the pivot is lifted to that height and the prop HANGS on the wall. At 0 the prop is
//                       seated on the FLOOR at the wall, which is where a towel rail was ending up.
//     freestanding      takes the prop off every wall run entirely and centres it in the room.
//     wallBacked        decides the clearance: 0.020 m to the plaster, or 0.050 m held off it.
//
// So all three are set from the spec rather than only the height. Heights are the middle of the range asked for and
// the toilet's own height respectively.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class SetBathroomWallClutter
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bathroom-wall-clutter.txt";

    /// <summary>Where each kind of wall clutter belongs, from the user's spec.</summary>
    private static readonly Dictionary<string, (float Height, string Note)> Spec = new()
    {
        { "TowelHanger", (1.20f, "towel racks: middle of the 1.0-1.5 m range asked for") },
        { "TissueHanger", (0.70f, "toilet paper: at toilet height, beside the bowl") },
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== BATHROOM WALL CLUTTER ==");
        sb.AppendLine();
        sb.AppendLine($"{"prefab",-38} {"mountH",7} {"below",7} {"wallBacked",10} {"freestanding",12}");
        sb.AppendLine(new string('-', 82));

        var changed = 0;

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var kind = KindOf(entry.prefabName);
            if (!Spec.TryGetValue(kind, out var spec))
                continue;

            sb.AppendLine($"{entry.prefabName,-38} {entry.mountHeight,7:F2} {entry.belowPivot,7:F3} " +
                          $"{(entry.wallBacked ? "yes" : "NO"),10} {(entry.freestanding ? "YES" : "no"),12}");

            var touched = false;

            // A PROP THAT IS NOT ON A WALL CANNOT BE MOUNTED ON ONE, so the two seating flags are corrected before
            // the height is set: without this the height only decides how high off the FLOOR it stands.
            if (!entry.wallBacked)
            {
                entry.wallBacked = true;
                touched = true;
            }

            if (entry.freestanding)
            {
                entry.freestanding = false;
                touched = true;
            }

            if (Mathf.Abs(entry.mountHeight - spec.Height) > 0.001f)
            {
                entry.mountHeight = spec.Height;
                touched = true;
            }

            if (touched)
                changed++;

            sb.AppendLine($"    -> mountHeight {spec.Height:F2}, wallBacked yes, freestanding no   ({spec.Note})");
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var problems = reread.Validate();

        sb.AppendLine();
        sb.AppendLine($"entries updated : {changed}");
        sb.AppendLine($"validation      : {(problems.Count == 0 ? "clean" : string.Join(" | ", problems))}");

        foreach (var note in reread.Notes)
            sb.AppendLine($"note            : {note}");

        sb.AppendLine();
        sb.AppendLine("read back:");
        foreach (var entry in reread.entries)
        {
            if (entry?.prefabName == null)
                continue;

            if (!Spec.ContainsKey(KindOf(entry.prefabName)))
                continue;

            sb.AppendLine($"    {entry.prefabName,-38} mountHeight={entry.mountHeight:F2} " +
                          $"wallBacked={(entry.wallBacked ? 1 : 0)} freestanding={(entry.freestanding ? 1 : 0)}");
        }

        Write(sb);
        return sb.ToString();
    }

    private static string KindOf(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
