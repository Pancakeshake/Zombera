using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Prints a saved layout prefab's own hierarchy, to confirm it stores the FURNITURE rather than the
///     building-hierarchy wrappers the room folder lives inside.
/// </summary>
public static class ProbeSavedLayout
{
    private const string Path =
        "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x6/HierarchyProbe.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(1024);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
        if (prefab == null)
            return "no prefab at " + Path;

        sb.AppendLine($"prefab: {Path}");
        sb.AppendLine($"root children = {prefab.transform.childCount}");
        foreach (Transform c in prefab.transform)
        {
            var src = PrefabUtility.GetCorrespondingObjectFromSource(c.gameObject);
            sb.AppendLine($"  - {c.name}   localPos={c.localPosition}   " +
                          $"prefabLink={(src == null ? "NONE" : src.name)}");
        }

        var authoring = prefab.GetComponent<RoomPropLayoutAuthoring>();
        sb.AppendLine($"layout tag: {(authoring == null ? "ABSENT" : authoring.DisplayLabel)}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
