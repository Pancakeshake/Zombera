// ProbeUmaGarmentReferences.cs
// Measures UMA's OWN garments so our fitted shirt has a reference to match: vertex and triangle counts, bone count,
// and - the number that matters most here - the ratio of distinct (position, UV) corners to distinct positions.
//
// A ratio near 1.0 means every vertex is SHARED and the mesh is a surface. Our imported Meshy garment measures 1.42
// (22,296 corners for 15,717 positions), which is why the Unity decimator sees almost every edge as a border and why
// every fit pass has to work in position space. If UMA's garments come out near 1.0, the soup is an import artefact and
// the target is unambiguous.
//
// Reads UMAMeshData through reflection because UMA ships as a compiled assembly; a renamed field reports NULL instead of
// failing to compile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeUmaGarmentReferences
{
    private static readonly string[] Paths =
    {
        "Assets/UMA/Content/Example/HumanFemale/Slots/Clothing/FemaleTshirt01.asset",
        "Assets/UMA/Content/Contrib/FemaleTankTop/FemaleTankTop_Slot.asset",
        "Assets/UMA/Content/Example/HumanMale/Slots/Clothing/M_Freebie Robeset Robe/M_Freebie Robeset Robe_Slot.asset",
        "Assets/UMA/Content/Example/HumanMale/Slots/Clothing/MaleJeans01.asset",
        "Assets/UMA/Content/Example/HumanMale/Slots/Clothing/M_Wrapped Pants_Slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_slot.asset"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("slot`tverts`ttris`tpositions`tcorners`tratio`tbones`tsubmeshes");

        for (var i = 0; i < Paths.Length; i++)
        {
            var path = Paths[i];
            if (!File.Exists(path) && AssetDatabase.LoadMainAssetAtPath(path) == null)
            {
                sb.AppendLine(Path.GetFileNameWithoutExtension(path) + "`tMISSING");
                continue;
            }

            var slot = AssetDatabase.LoadMainAssetAtPath(path);
            if (slot == null)
            {
                sb.AppendLine(Path.GetFileNameWithoutExtension(path) + "`tNOT LOADED");
                continue;
            }

            var meshData = Field(slot, "meshData");
            if (meshData == null)
            {
                sb.AppendLine(slot.name + "`tNO meshData (type " + slot.GetType().Name + ")");
                continue;
            }

            var vertices = Field(meshData, "vertices") as Vector3[];
            var uvs = Field(meshData, "uv") as Vector2[];
            var triangles = ReadTriangles(meshData);
            var hashes = Field(meshData, "boneNameHashes") as int[];

            if (vertices == null || vertices.Length == 0)
            {
                sb.AppendLine(slot.name + "`tNO vertices");
                continue;
            }

            var positions = new HashSet<(int, int, int)>();
            var corners = new HashSet<(int, int, int, int, int)>();

            for (var v = 0; v < vertices.Length; v++)
            {
                var p = Quantise(vertices[v]);
                positions.Add(p);
                if (uvs == null || v >= uvs.Length) continue;

                var uv = uvs[v];
                corners.Add((p.Item1, p.Item2, p.Item3,
                    Mathf.RoundToInt(uv.x * 100000f), Mathf.RoundToInt(uv.y * 100000f)));
            }

            // Per-CORNER counting for meshes whose UVs are per-vertex: the slot stores one UV per vertex, so the corner
            // count can never exceed the vertex count. That is itself the answer - UMA slots are already surfaces.
            var ratio = positions.Count > 0 ? corners.Count / (float)positions.Count : 0f;

            sb.AppendLine(slot.name + "`t" + vertices.Length + "`t" + triangles.Length / 3 + "`t" +
                          positions.Count + "`t" + corners.Count + "`t" + ratio.ToString("F3") + "`t" +
                          (hashes == null ? "?" : hashes.Length.ToString()) + "`t" +
                          (Field(meshData, "subMeshCount") is int sm ? sm : -1));
        }

        var directory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts/uma-fit");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "uma-garment-references.txt"), sb.ToString());
        return sb.ToString();
    }

    private static (int, int, int) Quantise(Vector3 v) =>
        (Mathf.RoundToInt(v.x * 10000f), Mathf.RoundToInt(v.y * 10000f), Mathf.RoundToInt(v.z * 10000f));

    private static int[] ReadTriangles(object meshData)
    {
        if (Field(meshData, "submeshes") is not Array submeshes) return Array.Empty<int>();

        var result = new List<int>(4096);
        for (var i = 0; i < submeshes.Length; i++)
            if (Field(submeshes.GetValue(i), "triangles") is int[] tris)
                result.AddRange(tris);

        return result.ToArray();
    }

    private static object Field(object target, string name)
    {
        if (target == null) return null;
        var field = target.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field == null ? null : field.GetValue(target);
    }
}
