// Points the hallway props the right way round.
//
// THE HALLWAY'S `frontIsNegativeZ` WAS A FRESH GUESS AND THE BEDROOM'S WAS AN AUTHORED DECISION, on the SAME
// prefabs. Both palettes name the same asset GUIDs and both report identical extents, so the two flags cannot
// disagree — and the scene settles which is right: bedroom furniture faces into its room, hallway dressers face
// their walls. `SetBedroomFacing` set the bedroom's true after inspection; the hallway palette was created later
// and its entries were guessed on first sight, which is where the 0 came from.
//
// THE GUESS IS THE PART THAT IS WRONG, not the prefabs. Corroborated from the geometry: a dresser's drawer fronts,
// handles and runners are the detailed side of the silhouette, and every hallway dresser carries far more vertices
// on its local -Z than its +Z — 3007 against 1791, 3817 against 2079, 2942 against 1758. The doored bookcases are
// starker still: 1180 against 148, because the doors are on the -Z face. So -Z is the front and 1 is correct.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FixHallwayFacing
{
    private const string HallwayPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Hallway_RoomPropPalette.asset";

    private const string BedroomPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/hallway-facing-fix.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("== HALLWAY FACING FIX ==");
        sb.AppendLine();

        var hallway = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(HallwayPalettePath);
        var bedroom = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(BedroomPalettePath);

        if (hallway == null)
        {
            Write(sb.AppendLine("!! no hallway palette"));
            return sb.ToString();
        }

        var changed = 0;
        var agreed = 0;
        var unmatched = 0;

        sb.AppendLine($"{"prefab",-42} {"was",4} {"now",4} {"bedroom",8} vertices(z<0 : z>0)");
        sb.AppendLine(new string('-', 96));

        foreach (var entry in hallway.entries)
        {
            if (entry?.prefabName == null)
                continue;

            // THE BEDROOM'S VALUE IS THE AUTHORITY WHERE IT HAS ONE, because it was set against the scene and the
            // prefab is the same asset. The geometric test below only decides entries the bedroom does not name.
            var reference = Matching(bedroom, entry.prefabName);
            var wanted = reference?.frontIsNegativeZ ?? VertexTest(entry, out _);

            if (reference != null)
                agreed++;
            else
                unmatched++;

            var was = entry.frontIsNegativeZ;
            if (was != wanted)
            {
                entry.frontIsNegativeZ = wanted;
                changed++;
            }

            var counts = Counts(entry);
            sb.AppendLine($"{entry.prefabName,-42} {(was ? 1 : 0),4} {(wanted ? 1 : 0),4} " +
                          $"{(reference == null ? "-" : reference.frontIsNegativeZ ? "1" : "0"),8} {counts}");
        }

        EditorUtility.SetDirty(hallway);
        AssetDatabase.SaveAssetIfDirty(hallway);
        AssetDatabase.Refresh();

        sb.AppendLine();
        sb.AppendLine($"entries changed          : {changed}");
        sb.AppendLine($"agreed with the bedroom  : {agreed}");
        sb.AppendLine($"decided by the geometry  : {unmatched}");

        // ── READ BACK, because a write and a correct asset are two different claims ───────────────────────────
        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(HallwayPalettePath);
        var stillWrong = 0;

        foreach (var entry in reread.entries)
            if (entry != null && !entry.frontIsNegativeZ)
                stillWrong++;

        sb.AppendLine($"read back: {reread.entries.Count} entries, {stillWrong} still facing +Z");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>The other palette's entry for the same prefab name, or null.</summary>
    private static RoomPropPaletteEntry Matching(RoomPropPalette palette, string prefabName)
    {
        if (palette?.entries == null)
            return null;

        foreach (var entry in palette.entries)
            if (entry != null && entry.prefabName == prefabName)
                return entry;

        return null;
    }

    /// <summary>True when the geometry carries more of itself on the local -Z side, which is the detailed face.</summary>
    private static bool VertexTest(RoomPropPaletteEntry entry, out string ignored)
    {
        ignored = null;
        var counts = Counts(entry);
        if (counts.Length == 0)
            return entry.frontIsNegativeZ;

        var split = counts.IndexOf(':');
        if (split <= 0)
            return entry.frontIsNegativeZ;

        var back = int.Parse(counts.Substring(0, split).Trim());
        var front = int.Parse(counts.Substring(split + 1).Trim());
        return back > front;
    }

    /// <summary>Vertex counts either side of the pivot on the depth axis, for the record.</summary>
    private static string Counts(RoomPropPaletteEntry entry)
    {
        var path = AssetDatabase.GUIDToAssetPath(entry.guid);
        var prefab = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return "(not found)";

        var back = 0;
        var front = 0;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;

            foreach (var vertex in mesh.vertices)
            {
                if (matrix.MultiplyPoint3x4(vertex).z < 0f) back++;
                else front++;
            }
        }

        return $"{back} : {front}";
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
