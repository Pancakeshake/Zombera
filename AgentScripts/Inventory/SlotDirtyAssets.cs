using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Slot check before HousePlanBaker: its AssetDatabase.SaveAssets() persists EVERY dirty asset, so the
///     bake may start only when no persistent asset is dirty. Lists dirty assets (path + type) and dirty
///     scenes. Read-only: saves, clears and loads nothing.
/// </summary>
public static class SlotDirtyAssets
{
    private const int MaxListed = 25;

    public static string Run()
    {
        var all = Resources.FindObjectsOfTypeAll<Object>();
        var dirty = 0;
        var builtIn = 0;
        var imported = 0;
        var listed = new StringBuilder();
        for (var i = 0; i < all.Length; i++)
        {
            var obj = all[i];
            if (obj == null || !EditorUtility.IsDirty(obj) || !AssetDatabase.Contains(obj))
                continue;

            var path = AssetDatabase.GetAssetPath(obj);
            if (!IsProjectPath(path))
            {
                builtIn++;
                continue;
            }

            // Only native assets (.asset/.prefab/.mat/...) are written by SaveAssets; importer products
            // such as Shader objects from .shader/.shadergraph files are flagged dirty but never saved.
            if (!AssetDatabase.IsNativeAsset(obj))
            {
                imported++;
                continue;
            }

            dirty++;
            if (dirty <= MaxListed)
                listed.Append(" [").Append(path).Append(" :").Append(obj.GetType().Name).Append(']');
        }

        var dirtyScenes = 0;
        for (var s = 0; s < EditorSceneManager.sceneCount; s++)
        {
            if (EditorSceneManager.GetSceneAt(s).isDirty)
                dirtyScenes++;
        }

        return "scanned=" + all.Length + " dirtyAssets=" + dirty + " dirtyImportedNotSavable=" + imported
            + " dirtyBuiltIn=" + builtIn
            + " dirtyScenes=" + dirtyScenes + listed;
    }

    /// <summary>Only files SaveAssets can write; built-in resources under Library/ are never saved.</summary>
    private static bool IsProjectPath(string path) =>
        !string.IsNullOrEmpty(path) &&
        (path.StartsWith("Assets/") || path.StartsWith("Packages/") || path.StartsWith("ProjectSettings/"));
}
