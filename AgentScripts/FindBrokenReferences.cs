using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Finds BROKEN object references - a field that points at an asset which no longer exists.
/// </summary>
/// <remarks>
///     <para>
///         A missing reference serialises as a non-zero <c>fileID</c>/<c>guid</c> that resolves to nothing,
///         so at runtime <c>objectReferenceValue</c> is null while <c>objectReferenceInstanceIDValue</c> is
///         still set. Checking that pair is how a deletion's damage is found: the field looks empty, which
///         is also what an intentionally-empty field looks like, so comparing the two values is the only way
///         to tell "never set" from "was set, asset is gone".
///     </para>
///     <para>
///         Written after a cleanup pass deleted the original per-zombie <c>Material.001*.mat</c> files. Those
///         were judged unreferenced by a scan whose keeper set excluded them, which is correct for judging
///         *textures* but wrong for judging the materials themselves - nothing vouched for them, so they all
///         looked disposable.
///     </para>
/// </remarks>
public static class FindBrokenReferences
{
    public static string Run()
    {
        var sb = new StringBuilder(6144);

        // Whole project, but .prefab and .asset only.
        //
        // Scenes are excluded on purpose: a scene that instances a prefab serialises
        // `m_SourcePrefab: {fileID: 100100000, guid: ...}` - the asset's main object rather than its root
        // GameObject - so scene references survived the rebuild intact and are the slowest files to walk.
        // A ScriptableObject field holding a GameObject is the shape that actually breaks, and that lives
        // in .asset files, which is where the ten ZombieTypes were found.
        var roots = new[]
        {
            "Assets",
        };

        var paths = new List<string>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), root)))
                continue;
            paths.AddRange(Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), root), "*",
                                              SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".prefab") || f.EndsWith(".asset") || f.EndsWith(".mat"))
                .Select(f => f.Replace(Directory.GetCurrentDirectory(), string.Empty)
                              .TrimStart('\\').Replace('\\', '/')));
        }

        sb.AppendLine($"scanning {paths.Count} asset(s) for broken object references");

        var broken = 0;
        foreach (var path in paths.OrderBy(p => p))
        {
            var obj = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (obj == null)
                continue;

            var hits = new List<string>();

            // A prefab is walked through its contents; anything else through its own serialization.
            if (obj is GameObject go)
            {
                foreach (var comp in go.GetComponentsInChildren<Component>(true))
                    Collect(comp, hits);
            }
            else
            {
                Collect(obj, hits);
            }

            if (hits.Count == 0)
                continue;

            broken += hits.Count;
            sb.AppendLine($"  {path}");
            foreach (var h in hits.Take(12))
                sb.AppendLine($"      {h}");
        }

        sb.AppendLine();
        sb.AppendLine($"TOTAL broken reference(s): {broken}");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Collect(Object target, List<string> hits)
    {
        if (target == null)
            return;

        SerializedObject so;
        try
        {
            so = new SerializedObject(target);
        }
        catch
        {
            return;
        }

        var prop = so.GetIterator();
        while (prop.NextVisible(true))
        {
            if (prop.propertyType != SerializedPropertyType.ObjectReference)
                continue;
            // Set-but-unresolved: the instance id survives, the object does not.
            if (prop.objectReferenceValue == null && prop.objectReferenceInstanceIDValue != 0)
                hits.Add($"{target.GetType().Name}.{prop.propertyPath} -> MISSING " +
                         $"(fileID {prop.objectReferenceInstanceIDValue})");
        }
    }
}
