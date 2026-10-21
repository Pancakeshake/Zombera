using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Writes the stock MaleHoodie prefab's exact rest pose (every node's local + world TRS) and its
/// material/texture references to huddie-roundtrip JSON, so the Blender export can be aligned onto
/// UMA space from measurement instead of a guess. Read-only on the project.
/// </summary>
public static class DumpHoodieRestPose
{
    private const string PrefabPath = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";
    private const string OutPath = @"A:\Zombera\hoodie-roundtrip\uma-hoodie-restpose.json";

    public static string Run()
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (go == null)
        {
            return "prefab not found: " + PrefabPath;
        }

        var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var skinNames = new HashSet<string>(
            smr != null ? smr.bones.Where(b => b != null).Select(b => b.name) : Enumerable.Empty<string>());

        var all = go.GetComponentsInChildren<Transform>(true);
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"prefab\": ").Append(Quote(go.name)).Append(",\n");
        sb.Append("  \"transformCount\": ").Append(all.Length).Append(",\n");

        if (smr != null)
        {
            var mesh = smr.sharedMesh;
            sb.Append("  \"skin\": {");
            sb.Append("\"smrName\": ").Append(Quote(smr.name));
            sb.Append(", \"boneCount\": ").Append(smr.bones.Length);
            sb.Append(", \"bindposeCount\": ").Append(mesh != null ? mesh.bindposes.Length : -1);
            sb.Append(", \"meshVertexCount\": ").Append(mesh != null ? mesh.vertexCount : -1);
            sb.Append(", \"rootBone\": ").Append(Quote(smr.rootBone != null ? smr.rootBone.name : string.Empty));
            sb.Append(", \"localBoundsCenter\": ").Append(Vec(mesh != null ? mesh.bounds.center : Vector3.zero));
            sb.Append(", \"localBoundsSize\": ").Append(Vec(mesh != null ? mesh.bounds.size : Vector3.zero));
            sb.Append("},\n");

            var texPaths = new List<string>();
            foreach (var mat in smr.sharedMaterials)
            {
                if (mat == null || mat.mainTexture == null)
                {
                    continue;
                }

                var p = AssetDatabase.GetAssetPath(mat.mainTexture);
                if (!string.IsNullOrEmpty(p))
                {
                    texPaths.Add(p);
                }
            }

            sb.Append("  \"materialTextures\": [")
              .Append(string.Join(", ", texPaths.Select(Quote)))
              .Append("],\n");
        }

        sb.Append("  \"nodes\": [\n");
        for (var i = 0; i < all.Length; i++)
        {
            var t = all[i];
            sb.Append("    {\"name\": ").Append(Quote(t.name));
            sb.Append(", \"parent\": ").Append(Quote(t.parent != null ? t.parent.name : string.Empty));
            sb.Append(", \"localPos\": ").Append(Vec(t.localPosition));
            sb.Append(", \"localRot\": ").Append(Quat(t.localRotation));
            sb.Append(", \"localScale\": ").Append(Vec(t.localScale));
            sb.Append(", \"worldPos\": ").Append(Vec(t.position));
            sb.Append(", \"worldRot\": ").Append(Quat(t.rotation));
            sb.Append(", \"skinBone\": ").Append(skinNames.Contains(t.name) ? "true" : "false");
            sb.Append('}');
            sb.Append(i == all.Length - 1 ? "\n" : ",\n");
        }

        sb.Append("  ]\n}\n");

        File.WriteAllText(OutPath, sb.ToString());
        AssetDatabase.Refresh();

        return "wrote " + OutPath
               + " nodes=" + all.Length
               + " skinBones=" + skinNames.Count
               + " tex=" + (smr != null ? smr.sharedMaterials.Length : 0);
    }

    private static string Quote(string s)
    {
        return "\"" + (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string Vec(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "[{0:R}, {1:R}, {2:R}]", v.x, v.y, v.z);
    }

    private static string Quat(Quaternion q)
    {
        return string.Format(CultureInfo.InvariantCulture, "[{0:R}, {1:R}, {2:R}, {3:R}]", q.x, q.y, q.z, q.w);
    }
}
