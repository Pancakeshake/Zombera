// Re-reads the kitchen palette from disk so the RUNNING editor's cached instance matches the file.
//
// WHY THIS IS NEEDED AT ALL. A ScriptableObject loaded by `AssetDatabase.LoadAssetAtPath` is cached for the whole
// editor session, and the verification probes flip `randomiseLayout` in memory to exercise both paths. A probe
// that leaves it off poisons that cache: the asset on disk says 1, the panel's next placement reads false, and
// nothing short of a reimport or a restart puts them back in agreement. Run this after any probe that touches it.
//
// The asset is NOT written — only re-read.
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ReimportKitchenPalette
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    public static string Run()
    {
        AssetDatabase.ImportAsset(PalettePath, ImportAssetOptions.ForceUpdate);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! could not load {PalettePath}";

        return $"reimported: randomiseLayout={palette.randomiseLayout}, " +
               $"fittedRun={palette.fittedRun}, jointOverlap={palette.jointOverlap:F3}, " +
               $"runDepth={palette.runDepth:F2}, roomType={palette.roomTypeName}, " +
               $"entries={palette.entries.Count}";
    }
}
