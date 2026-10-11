using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Lists every arch piece in a prefab with the kit prefab it came from, its position and its YAW.
/// </summary>
/// <remarks>
///     Yaw is the thing under test here: a hand correction that only changes rotations cannot be understood
///     from names and positions, because the name and position are identical on both sides. Pairing each
///     placed piece with the kit piece it instantiates is what says whether the turned piece is a Standard,
///     a Left or a Right — and only a Right is supposed to be turned.
/// </remarks>
public static class ProbeArchYaw
{
    private static readonly (string label, string path)[] Files =
    {
        ("YOURS 6x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3 1.prefab"),
        ("YOURS 5x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6 1.prefab"),
        ("GENERATED 6x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_2.prefab"),
        ("GENERATED 5x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/Residential_1_Bedroom_5x5_2.prefab"),
        ("GENERATED 4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3_2.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var (label, path) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine("=== " + label + "   " + Path.GetFileName(path) + "  loaded=" + (go != null));
            if (go == null)
            {
                Sb.AppendLine();
                continue;
            }

            var rows = new List<string>();

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                             n.StartsWith("ArchHeader_", System.StringComparison.Ordinal);
                if (!isArch) continue;
                if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                var kit = source != null ? source.name : "(no prefab link)";

                var p = t.localPosition;
                rows.Add(n.PadRight(26)
                         + " pos=(" + p.x.ToString("0.00").PadLeft(6) + "," + p.z.ToString("0.00").PadLeft(6) + ")"
                         + " yaw=" + t.localEulerAngles.y.ToString("0").PadLeft(4)
                         + "  kit=" + kit);
            }

            rows.Sort(System.StringComparer.Ordinal);
            Sb.AppendLine("  archPieces=" + rows.Count);
            foreach (var r in rows) Sb.AppendLine("    " + r);
            Sb.AppendLine();
        }

        File.WriteAllText("artifacts/probe-archyaw.txt", Sb.ToString());
        Debug.Log("ProbeArchYaw wrote artifacts/probe-archyaw.txt");
    }
}
