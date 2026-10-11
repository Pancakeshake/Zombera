using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Prints what is selected in the Editor, with its full hierarchy path and local transform.</summary>
public static class ProbeSelection
{
    public static void Run()
    {
        var sb = new StringBuilder();
        var active = Selection.activeGameObject;
        sb.Append("selection active=").Append(active == null ? "(none)" : active.name)
            .Append(" count=").Append(Selection.gameObjects.Length);

        foreach (var go in Selection.gameObjects)
        {
            var t = go.transform;
            sb.Append("\n  path=").Append(PathOf(go))
                .Append("\n    localPos=").Append(t.localPosition.ToString("F3"))
                .Append("  lossyPos=").Append(t.position.ToString("F3"))
                .Append("  localRot=").Append(t.localRotation.eulerAngles.ToString("F1"))
                .Append("  parent=").Append(t.parent == null ? "(root)" : t.parent.name);

            var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
            if (source != null)
            {
                var srcPath = AssetDatabase.GetAssetPath(source);
                sb.Append("\n    sourcePrefab=").Append(source.name).Append("  at=").Append(srcPath);
            }
        }

        Debug.Log("[ProbeSelection] " + sb);
    }

    private static string PathOf(GameObject go)
    {
        var path = go.name;
        var t = go.transform.parent;
        while (t != null)
        {
            path = t.name + "/" + path;
            t = t.parent;
        }

        return path;
    }
}
