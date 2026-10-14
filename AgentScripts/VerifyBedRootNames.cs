// Reports the root GameObject NAME inside each renamed bed prefab, and whether the studio's instances carry a
// name override that hides it.
//
// WHY THIS MATTERS SEPARATELY FROM THE FILE NAME. A prefab INSTANCE in a scene stores its own name, and when that
// differs from the prefab's root the difference is a property override. So renaming the file and the prefab root
// updates the Project window and every clean instance, while a scene placed earlier keeps showing whatever name it
// was given — which is exactly what the studio grid shows after the rename: new file names, old hierarchy names.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class VerifyBedRootNames
{
    private const string StudioScene = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";
    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/bed-root-names.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        // ── 1. THE PREFAB ROOTS ───────────────────────────────────────────────────────────────────────────
        var mismatched = 0;
        var checkedCount = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { BedroomFolder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);
            if (file.StartsWith("Closet", System.StringComparison.OrdinalIgnoreCase) ||
                file.StartsWith("Drawer", System.StringComparison.OrdinalIgnoreCase))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            checkedCount++;
            if (prefab.name == file)
                continue;

            mismatched++;
            if (mismatched <= 10)
                sb.AppendLine($"  prefab root '{prefab.name}' != file '{file}'");
        }

        sb.AppendLine($"prefab roots: {checkedCount} checked, {mismatched} whose root name differs from the file");
        sb.AppendLine();

        // ── 2. THE STUDIO'S INSTANCES ─────────────────────────────────────────────────────────────────────
        var scene = default(Scene);
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).path == StudioScene)
                scene = SceneManager.GetSceneAt(i);

        if (!scene.IsValid())
        {
            sb.AppendLine("studio scene is not open — instance names not checked");
            Write(sb);
            return sb.ToString();
        }

        var overridden = 0;
        var clean = 0;
        foreach (var root in scene.GetRootGameObjects())
            Walk(root.transform, sb, ref overridden, ref clean);

        sb.AppendLine();
        sb.AppendLine($"studio instances: {clean} show their prefab's own name, {overridden} carry a name override");
        Write(sb);
        return sb.ToString();
    }

    private static void Walk(Transform t, StringBuilder sb, ref int overridden, ref int clean)
    {
        if (PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
            var path = source == null ? null : AssetDatabase.GetAssetPath(source);
            if (path != null && path.StartsWith(BedroomFolder, System.StringComparison.Ordinal))
            {
                var hasNameOverride = false;
                foreach (var modification in PrefabUtility.GetPropertyModifications(t.gameObject))
                    if (modification.propertyPath == "m_Name")
                        hasNameOverride = true;

                if (hasNameOverride)
                {
                    overridden++;
                    if (overridden <= 12)
                        sb.AppendLine($"  instance '{t.name}' overrides the name of " +
                                      $"'{Path.GetFileNameWithoutExtension(path)}'");
                }
                else
                {
                    clean++;
                }
            }
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), sb, ref overridden, ref clean);
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
