// Regenerates the Bedroom palette's cached validation notes, so the advisory list stops naming closets that no
// longer exist under those names.
//
// `Validate()` clears `Notes` and rebuilds it from the palette's own entries, so running it is the whole fix —
// the strings in the asset are a snapshot of the last time it ran, not a live reference.
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Editor;

public static class RefreshBedroomPaletteNotes
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        var before = palette.Notes.Count;
        var staleBefore = 0;
        foreach (var note in palette.Notes)
            if (note.Contains("Closet"))
                staleBefore++;

        var problems = palette.Validate();

        var staleAfter = 0;
        foreach (var note in palette.Notes)
            if (note.Contains("Closet"))
                staleAfter++;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"notes          : {before} -> {palette.Notes.Count}");
        sb.AppendLine($"naming a Closet: {staleBefore} -> {staleAfter}");
        sb.AppendLine($"problems       : {problems.Count}");

        return sb.ToString();
    }
}
