// Refreshes the asset database, then rebuilds RoomSettings.LayoutSets from what is actually on disk.
//
// The wiring tool only sees assets the AssetDatabase has imported, so deleting a layout prefab outside Unity
// leaves it offering a stale entry: Wire() kept reporting the deleted layout until a refresh had run. Removing
// the prefab without this would leave RoomSettings pointing at nothing.
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class RefreshAndWireLayouts
{
    public static void Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var sb = new StringBuilder();
        sb.AppendLine("layouts present in the tree after refresh:");

        const string root = "Assets/02_Shared/Prefabs/Prop_Placement";
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var hasSet = prefab != null && prefab.GetComponent<RoomLayoutSet>() != null;
            sb.AppendLine($"  {path}   RoomLayoutSet={hasSet}");
        }

        sb.AppendLine();
        sb.AppendLine(Zombera.Editor.RoomLayoutSetup.Wire());

        var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset");
        sb.AppendLine();
        sb.AppendLine("RoomSettings.LayoutSets after wiring = "
                      + (settings?.LayoutSets?.Length ?? 0));

        if (settings?.LayoutSets != null)
            foreach (var set in settings.LayoutSets)
                sb.AppendLine("  " + (set == null ? "(null entry)" : set.name));

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "layout-wiring.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[RefreshAndWireLayouts] wrote " + outPath);
    }
}
