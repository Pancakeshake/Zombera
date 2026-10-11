using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints the distinct piece coordinates in a prefab and their residues modulo the cell size, so the grid
///     the pieces actually sit on can be READ instead of assumed.
/// </summary>
/// <remarks>
///     Every attempt to key pieces to cells by formula has failed, including a search over candidate origin
///     offsets which scored ZERO — proof that no half-cell shift fits. That means the assumption underneath
///     all of them is wrong, not the arithmetic. Printing the raw coordinate set is what shows which one it
///     is: residues of 1.45 and 0.05 say the pieces sit 0.05 off a 3 m grid, which is the thickness pull,
///     while residues spread evenly across 0..3 would say the pieces are not on a grid at all.
/// </remarks>
public static class ProbeCoordSet
{
    private const float Cell = 3f;

    private static readonly (string label, string path)[] Files =
    {
        ("REFERENCE", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6.prefab"),
        ("REPORTED", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6 1.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var (label, path) in Files)
            Dump(label, path);

        File.WriteAllText("artifacts/probe-coordset.txt", Sb.ToString());
        Debug.Log("ProbeCoordSet wrote artifacts/probe-coordset.txt");
    }

    private static void Dump(string label, string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + label + "   " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        var interior = new List<(string name, Vector3 p, float yaw)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                         n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            interior.Add((n, t.localPosition, t.localEulerAngles.y));
        }

        // Distinct X and Z, with the residue against a 3 m grid.
        var xs = new SortedSet<float>();
        var zs = new SortedSet<float>();
        foreach (var (_, p, _) in interior)
        {
            xs.Add(Mathf.Round(p.x * 100f) / 100f);
            zs.Add(Mathf.Round(p.z * 100f) / 100f);
        }

        Sb.AppendLine("  pieces=" + interior.Count);
        Sb.AppendLine("  distinct X (" + xs.Count + "):");
        foreach (var x in xs)
            Sb.AppendLine("      x=" + x.ToString("0.00").PadLeft(8)
                          + "   /3=" + (x / Cell).ToString("0.000").PadLeft(8)
                          + "   residue=" + (x - Mathf.Round(x / Cell) * Cell).ToString("+0.00;-0.00").PadLeft(7));
        Sb.AppendLine("  distinct Z (" + zs.Count + "):");
        foreach (var z in zs)
            Sb.AppendLine("      z=" + z.ToString("0.00").PadLeft(8)
                          + "   /3=" + (z / Cell).ToString("0.000").PadLeft(8)
                          + "   residue=" + (z - Mathf.Round(z / Cell) * Cell).ToString("+0.00;-0.00").PadLeft(7));

        // Pairwise gaps of exactly one cell along each axis, which is how a tileable run reveals itself.
        Sb.AppendLine("  X values that are exactly one cell apart from another X:");
        var xList = new List<float>(xs);
        for (var i = 0; i < xList.Count; i++)
        for (var j = i + 1; j < xList.Count; j++)
            if (Mathf.Abs(xList[j] - xList[i] - Cell) < 0.02f)
                Sb.AppendLine("      " + xList[i].ToString("0.00") + " -> " + xList[j].ToString("0.00"));

        Sb.AppendLine();
    }
}
