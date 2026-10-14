// Turns the towel racks through 180 degrees.
//
// THE USER'S REPORT, and they can see the scene: all seven towel racks are the right way UP, in the right POSITION,
// along the right wall — and facing the wall instead of the room. That is purely a yaw, and the yaw is what
// `frontIsNegativeZ` selects.
//
// WHY THE EARLIER PASS LEFT THEM ALONE, AND WHY THAT WAS WRONG. It argued that flag 1 would put a rack's geometry
// 79 mm inside the plaster. The arithmetic was wrong, and it is worth writing down because it is the whole reason
// this took three attempts:
//
//     flag 0:  distance from wall = offWall + local_z,  offWall = clearance - MinDepth
//     flag 1:  distance from wall = offWall - local_z,  offWall = clearance + MaxDepth
//
// THE SIGN FLIPS WITH THE FLAG, because the flag turns the prop through 180 degrees at the same time as it chooses
// the wall-side extreme. For a prop whose geometry lies WHOLLY ON ONE SIDE of its pivot — every wall rail here does,
// TowelHanger_081x010x006_White spans local z [-0.099 .. 0.000] — both flags therefore produce the SAME occupied
// span, [clearance, clearance + depth], and differ ONLY in which end of the object is at the wall. So flipping
// cannot bury a rail; it can only turn it round. Treating the two as if one were unsafe is what kept the racks
// facing the wall.
//
// The 180 degrees is verified in the scene by the user, which is the only evidence that can settle a facing.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FlipTowelRacks
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/towel-rack-flip.txt";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== TOWEL RACK FLIP ==");
        sb.AppendLine();
        sb.AppendLine($"{"prefab",-38} {"was",4} {"now",4}  depth extents");
        sb.AppendLine(new string('-', 88));

        var changed = 0;

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("TowelHanger", System.StringComparison.Ordinal))
                continue;

            var was = entry.frontIsNegativeZ;

            // ONLY THE TOWEL RACKS CHANGE. The user reported the rest of the room as correct, and the tissue
            // holders were confirmed at flag 0 by the same eye, so nothing else is touched.
            entry.frontIsNegativeZ = true;
            if (!was)
                changed++;

            sb.AppendLine($"{entry.prefabName,-38} {(was ? 1 : 0),4} 1    " +
                          $"minDepth={entry.minDepth,7:F3} maxDepth={entry.maxDepth,7:F3} " +
                          $"below={entry.belowPivot:F3} mount={entry.mountHeight:F2}");
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var racks = 0;
        var facing = 0;

        foreach (var entry in reread.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("TowelHanger", System.StringComparison.Ordinal))
                continue;

            racks++;
            if (entry.frontIsNegativeZ)
                facing++;
        }

        sb.AppendLine();
        sb.AppendLine($"entries changed : {changed}");
        sb.AppendLine($"read back       : {facing} of {racks} towel racks now face the room");
        sb.AppendLine($"validation      : {(reread.Validate().Count == 0 ? "clean" : "PROBLEMS")}");

        Write(sb);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
