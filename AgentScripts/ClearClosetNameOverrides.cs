// Clears the stale NAME OVERRIDE on every closet instance in the open Prop Studio scene, so the Hierarchy shows
// the prefab's new name instead of the one it was placed under.
//
// Same job as ClearBedNameOverrides, for the renamed closets: a placed prefab stores its own name, and when that
// differs from the prefab's root the difference is a property override that survives any later rename on disk.
//
// The scene is left DIRTY FOR THE USER TO SAVE.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ClearClosetNameOverrides
{
    private const string StudioScene = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/closet-name-overrides.txt";

    private static readonly string[] Kinds =
    {
        "Armoire", "Wardrobe", "Locker", "Linen", "Hutch", "Broom", "Etagere", "Bookcase",
        "Cupboard_", "Shelf_",
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var scene = default(Scene);
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).path == StudioScene)
                scene = SceneManager.GetSceneAt(i);

        if (!scene.IsValid())
        {
            sb.AppendLine("!! the studio scene is not open, so there is nothing to clear");
            Write(sb);
            return sb.ToString();
        }

        var cleared = 0;
        var failed = 0;
        foreach (var root in scene.GetRootGameObjects())
            Walk(root.transform, sb, ref cleared, ref failed);

        sb.AppendLine($"cleared {cleared} closet name override(s), {failed} could not be cleared");
        sb.AppendLine("the studio scene is now DIRTY — save it yourself when you are happy with the layout");

        Write(sb);
        return sb.ToString();
    }

    private static void Walk(Transform t, StringBuilder sb, ref int cleared, ref int failed)
    {
        if (PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
            var path = source == null ? null : AssetDatabase.GetAssetPath(source);
            if (path != null && IsCloset(Path.GetFileNameWithoutExtension(path)))
                Clear(t.gameObject, source, sb, ref cleared, ref failed);
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), sb, ref cleared, ref failed);
    }

    private static bool IsCloset(string name)
    {
        foreach (var kind in Kinds)
            if (name.StartsWith(kind, System.StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    private static void Clear(GameObject instance, GameObject source, StringBuilder sb, ref int cleared,
        ref int failed)
    {
        var modifications = PrefabUtility.GetPropertyModifications(instance);
        if (modifications == null)
            return;

        var kept = new List<PropertyModification>(modifications.Length);
        foreach (var modification in modifications)
            if (modification.propertyPath != "m_Name")
                kept.Add(modification);

        if (kept.Count == modifications.Length)
            return;

        try
        {
            PrefabUtility.SetPropertyModifications(instance, kept.ToArray());
            cleared++;
            if (cleared <= 6)
                sb.AppendLine($"  '{instance.name}' -> '{source.name}'");
        }
        catch (System.Exception error)
        {
            failed++;
            sb.AppendLine($"  !! '{instance.name}': {error.Message}");
        }
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
