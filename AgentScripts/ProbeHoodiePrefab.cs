using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Dumps the stock MaleHoodie prefab's transform hierarchy so the Blender export can place its
/// missing UMA bone nodes (Hips / LowerBack / LeftUpLeg / RightUpLeg) at the real race positions
/// instead of guessing them. Read-only.
/// </summary>
public static class ProbeHoodiePrefab
{
    private const string Path = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";

    private static readonly string[] Want =
    {
        "Root", "Global", "Position", "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
        "LeftShoulder", "LeftArm", "RightShoulder", "RightArm", "LeftUpLeg", "RightUpLeg",
        "LeftGluteus", "RightGluteus", "LeftUpLegAdjust", "RightUpLegAdjust", "LowerBackAdjust"
    };

    public static string Run()
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
        if (go == null)
        {
            return "prefab not found: " + Path;
        }

        var sb = new StringBuilder();
        var all = go.GetComponentsInChildren<Transform>(true);
        sb.AppendLine("prefab=" + go.name + " transforms=" + all.Length);

        var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr != null)
        {
            var mesh = smr.sharedMesh;
            sb.AppendLine("smr=" + smr.name
                          + " bones=" + smr.bones.Length
                          + " bindposes=" + (mesh != null ? mesh.bindposes.Length : -1)
                          + " meshVerts=" + (mesh != null ? mesh.vertexCount : -1)
                          + " rootBone=" + (smr.rootBone != null ? smr.rootBone.name : "null"));
        }

        sb.AppendLine("--- wanted nodes (position = local to prefab root) ---");
        foreach (var name in Want)
        {
            var t = all.FirstOrDefault(x => x.name == name);
            if (t == null)
            {
                sb.AppendLine(name.PadRight(18) + " ABSENT");
                continue;
            }

            sb.AppendLine(string.Format("{0,-18} parent={1,-18} pos=({2:F4}, {3:F4}, {4:F4})",
                name,
                t.parent != null ? t.parent.name : "-",
                t.position.x, t.position.y, t.position.z));
        }

        var hips = all.FirstOrDefault(x => x.name == "Hips");
        sb.AppendLine("Hips path=" + (hips != null ? GetPath(hips) : "<none>"));

        var rootBoneT = all.FirstOrDefault(x => x.name == "Root");
        sb.AppendLine("Root node present=" + (rootBoneT != null)
                      + (rootBoneT != null ? " path=" + GetPath(rootBoneT) : string.Empty));

        sb.AppendLine("--- full hierarchy (depth-prefixed) ---");
        foreach (var t in all)
        {
            sb.AppendLine(new string(' ', Depth(t) * 2) + t.name);
        }

        return sb.ToString();
    }

    private static int Depth(Transform t)
    {
        var d = 0;
        for (var p = t.parent; p != null; p = p.parent)
        {
            d++;
        }

        return d;
    }

    private static string GetPath(Transform t)
    {
        var parts = new List<string>();
        for (var cur = t; cur != null; cur = cur.parent)
        {
            parts.Add(cur.name);
        }

        parts.Reverse();
        return string.Join("/", parts);
    }
}
