// Sets `frontIsNegativeZ` on the bedroom palette, which is what decides which end of a prop goes against the wall
// and whether its front or its back faces the room.
//
// THE FLAG IS FALSE ON ALL 150 ENTRIES AND THE MODELS ARE AUTHORED THE OTHER WAY.
//
//   * The wardrobe doors are on the local -Z side: `Armoire_257x89x254_White` has a MIRROR in its door, and the
//     mirror is the face seen from -Z. The drawers agree — `Tallboy_036x031x088_White` shows its four drawer
//     fronts from -Z.
//   * A bed's headboard is at local +Z. Measured as the mean height of the geometry in each quarter of the bed's
//     local Z: 0.52, 0.57, 0.58, 0.59 — the tall end is the +Z one.
//
// BOTH WANT LOCAL +Z AGAINST THE WALL, which is the same answer: the wardrobe's doors are then facing the room,
// and the bed's headboard is against the wall. With the flag false the placer does the opposite on both counts —
// `WallSideDepth` picks `MinDepth` so the local -Z edge is stood against the wall, and `FacingYaw` leaves the
// local +Z end pointing into the room, so every wardrobe shows the room its back and every bed puts its foot to
// the wall.
//
// WRITTEN THROUGH UNITY'S SERIALIZER. Hand-editing these assets has already failed once here: the text was on
// disk and the loaded object still reported the old value.
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Editor;

public static class SetBedroomFacing
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        var flipped = 0;
        var already = 0;

        foreach (var entry in palette.entries)
        {
            if (entry.frontIsNegativeZ)
            {
                already++;
                continue;
            }

            entry.frontIsNegativeZ = true;
            flipped++;
        }

        // AND THE ROOM TYPE KEEPS ITS DOORWAYS CLEAR, whatever the tool window's toggle happens to say. The toggle
        // is a persisted preference, so it defaults to off and remembers whatever was last clicked; a bedroom's
        // door is not a preference.
        var wasAvoiding = palette.avoidDoorWalls;
        palette.avoidDoorWalls = true;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        // Re-read from disk rather than trusting the object in memory.
        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var nowTrue = 0;
        foreach (var entry in reloaded.entries)
            if (entry.frontIsNegativeZ)
                nowTrue++;

        sb.AppendLine($"entries        : {reloaded.entries.Count}");
        sb.AppendLine($"flipped        : {flipped}");
        sb.AppendLine($"already true   : {already}");
        sb.AppendLine($"true after save: {nowTrue} (must equal the entry count)");
        sb.AppendLine($"avoidDoorWalls : {wasAvoiding} -> {reloaded.avoidDoorWalls}");

        // A spot check on the two props the decision was made from, so the answer is stated in their own terms.
        foreach (var entry in reloaded.entries)
        {
            if (entry.prefabName == null ||
                (!entry.prefabName.StartsWith("Armoire_257") && !entry.prefabName.StartsWith("Bed_Large_191")))
                continue;

            sb.AppendLine($"  {entry.prefabName}: frontIsNegativeZ={entry.frontIsNegativeZ} " +
                          $"minDepth={entry.minDepth:F2} maxDepth={entry.maxDepth:F2}");
        }

        return sb.ToString();
    }
}
