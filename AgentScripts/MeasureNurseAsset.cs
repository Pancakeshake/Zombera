// Measure the imported nurse's REAL world size and orientation, and the transform chain that gets there.
//
// Why: the first check printed mesh.bounds.size = (0.016, 0.017, 0.003) for a 1.9 m character - 100x too
// small. That is either (a) a harmless armature scale on the root, or (b) the 100x trap the weapons
// pipeline documents. Only the world-space renderer bounds and the transform chain can tell them apart.
//
// Run:
//   unity command run_script --file AgentScripts/MeasureNurseAsset.cs --entry MeasureNurseAsset.Run --project-path A:\Zombera
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class MeasureNurseAsset
{
    private const string FbxPath = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";

    public static string Run()
    {
        var sb = new StringBuilder();
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (root == null)
        {
            sb.AppendLine("asset not loadable");
            return sb.ToString();
        }

        sb.AppendLine("root: " + root.name + "  localScale=" + root.transform.localScale.ToString("F4"));
        PrintChain(sb, root.transform, 0);

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            sb.AppendLine("no renderers");
            return sb.ToString();
        }

        var b = renderers[0].bounds;                     // WORLD-space bounds
        sb.AppendLine("WORLD bounds size = " + b.size.ToString("F3"));
        sb.AppendLine("WORLD bounds min  = " + b.min.ToString("F3"));
        sb.AppendLine("WORLD bounds max  = " + b.max.ToString("F3"));
        sb.AppendLine("height axis       = " + TallestAxis(b.size) + "  (want Y for Unity upright)");
        sb.AppendLine("height            = " + Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)).ToString("F3") + " m");

        // Where is the skeleton rooted, and does its world scale match the mesh?
        var skins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var s in skins)
        {
            sb.AppendLine("skinned: " + s.name + " bones=" + s.bones.Length
                          + " lossyScale=" + s.transform.lossyScale.ToString("F5")
                          + " matCount=" + s.sharedMaterials.Length);
            if (s.bones.Length > 0 && s.bones[0] != null)
            {
                var t = s.bones[0].transform;
                sb.AppendLine("  rootBone=" + t.name + " worldPos=" + t.position.ToString("F3")
                              + " lossyScale=" + t.lossyScale.ToString("F5"));
            }
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void PrintChain(StringBuilder sb, Transform t, int depth)
    {
        if (depth > 6) return;
        sb.AppendLine(new string(' ', depth * 2 + 2) + t.name
                      + " localScale=" + t.localScale.ToString("F4")
                      + " lossy=" + t.lossyScale.ToString("F5"));
        for (var i = 0; i < t.childCount && i < 8; i++)
        {
            PrintChain(sb, t.GetChild(i), depth + 1);
        }
    }

    private static string TallestAxis(Vector3 s)
    {
        if (s.y >= s.x && s.y >= s.z) return "Y";
        return s.x >= s.z ? "X" : "Z";
    }
}
