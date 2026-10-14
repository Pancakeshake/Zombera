// Turns on the bedside pair for the Bedroom palette: a Lowboy either side of a large bed.
//
// WRITTEN THROUGH UNITY'S SERIALIZER, like every other palette edit here.
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class SetBedroomBedside
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(2048);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        sb.AppendLine($"before: bedside='{palette.bedsidePrefix}' anchor='{palette.bedsideAnchorPrefix}'");

        palette.bedsidePrefix = "Lowboy";
        palette.bedsideAnchorPrefix = "Bed_Large";

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine($"after : bedside='{reloaded.bedsidePrefix}' anchor='{reloaded.bedsideAnchorPrefix}'");

        // How many Lowboys there are to choose from, and what they measure — the piece has to fit a gap beside a
        // bed, so the count and the widths are the whole feasibility question.
        var folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
        var found = 0;
        var widths = new StringBuilder();

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (!name.StartsWith("Lowboy", System.StringComparison.Ordinal))
                continue;

            found++;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var box = new Bounds();
            var any = false;
            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = renderer.bounds; any = true; }
                else box.Encapsulate(renderer.bounds);
            }

            widths.Append($"{box.size.x:F2} ");
        }

        sb.AppendLine($"Lowboy prefabs: {found}, run-axis widths: {widths}");

        return sb.ToString();
    }
}
