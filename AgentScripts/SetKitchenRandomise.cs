// Sets the kitchen palette's `randomiseLayout` through Unity's OWN serializer and saves just that asset.
//
// WHY NOT HAND-EDIT THE YAML. Adding `randomiseLayout: 1` to the .asset by hand did not take: after
// `AssetDatabase.ImportAsset(..., ForceUpdate)` the loaded object still reported False, with the line still present
// in the file. Whatever the reason — a field the importer will not accept from hand-written YAML, or an ordering
// rule — the reliable writer is the one Unity uses itself, and the verification is a re-read.
//
// Only this one asset is written. `AssetDatabase.SaveAssets()` is deliberately NOT used: it saves every dirty
// object in the project and has silently reverted unrelated edits in this repo before.
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class SetKitchenRandomise
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! could not load {PalettePath}";

        var before = palette.randomiseLayout;
        palette.randomiseLayout = true;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        // RE-READ FROM DISK, so the answer is what was persisted rather than what was set in memory.
        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (reloaded == null)
            return "!! could not reload the palette after saving";

        return $"randomiseLayout {before} -> set true; after saving and reloading: " +
               $"{reloaded.randomiseLayout} (fittedRun={reloaded.fittedRun}, " +
               $"entries={reloaded.entries.Count})";
    }
}
