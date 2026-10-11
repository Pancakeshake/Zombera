using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints every External wall's world position and index, so the front door's segment index and the
///     room cell it opens onto can be read off directly. Read-only.
/// </summary>
public static class ProbeFrontDoor
{
    public static void Run()
    {
        var listPath = "artifacts/_last-prefab.txt";
        var prefabPath = File.ReadAllText(listPath).Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[ProbeFrontDoor] cannot load " + prefabPath);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        var ext = root.transform.Find("Walls/External");
        if (ext == null)
        {
            Debug.LogError("[ProbeFrontDoor] no Walls/External");
            return;
        }

        var c = CultureInfo.InvariantCulture;
        for (var i = 0; i < ext.childCount; i++)
        {
            var t = ext.GetChild(i);
            var p = t.position;
            var kind = t.name.Substring(t.name.LastIndexOf('_') + 1);
            var label = t.name.Replace("Wall_L0_", string.Empty);
            sb.AppendLine(string.Format(c, "{0,-24} world=({1,8:0.###},{2,8:0.###}) kind={3}",
                label, p.x, p.z, kind));
        }

        File.WriteAllText("artifacts/frontdoordump.txt", sb.ToString());
        Debug.Log("[ProbeFrontDoor] wrote artifacts/frontdoordump.txt, external=" + ext.childCount);
    }
}
