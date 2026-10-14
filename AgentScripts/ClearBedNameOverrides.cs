// Clears the stale NAME OVERRIDE on every bed instance in the open Prop Studio scene, so the Hierarchy shows the
// prefab's new name instead of the one it was placed under.
//
// WHY THE OVERRIDE EXISTS AT ALL. Placing a prefab records the instance's own name, and when that differs from the
// prefab's root the difference is stored as a property modification. So a bed renamed on disk keeps its old
// hierarchy label for ever until the override is removed — 54 instances out of 54 in this scene, all of them.
//
// REMOVING THE OVERRIDE IS BETTER THAN SETTING THE NAME: clearing it makes the instance INHERIT the prefab's name,
// so a later rename of the prefab flows through automatically instead of leaving another stale label behind.
//
// The scene is left DIRTY FOR THE USER TO SAVE. Nothing here writes it, and the studio is their workspace.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ClearBedNameOverrides
{
    private const string StudioScene = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";
    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/bed-name-overrides.txt";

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

        sb.AppendLine($"cleared {cleared} name override(s), {failed} could not be cleared");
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
            if (path != null && path.StartsWith(BedroomFolder, System.StringComparison.Ordinal))
                Clear(t.gameObject, source, sb, ref cleared, ref failed);
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), sb, ref cleared, ref failed);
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
            if (cleared <= 8)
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
