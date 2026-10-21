using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Agent-side step: assign the variant prefab to every ZombieType asset and report the result.
///     Lives outside Assets/ on purpose - a file under Assets/ would be imported as project source and
///     trigger a real recompile, which is the cost this route exists to avoid.
/// </summary>
public static class ZombieWiringStep
{
    private const string ReportPath = "artifacts/zombie-wiring/assign-report.txt";

    public static string AssignAndReport()
    {
        var assignReport = Zombera.Editor.ZombieTypePrefabAssignmentTool.AssignPrefabsFromVariantFolders();

        var sb = new StringBuilder();
        sb.AppendLine("assign: " + assignReport);
        sb.AppendLine();

        var guids = AssetDatabase.FindAssets("t:ZombieType");
        var withPrefab = 0;
        var withController = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var zombieType = AssetDatabase.LoadAssetAtPath<ZombieType>(path);
            if (zombieType == null) continue;

            var prefab = zombieType.prefab;
            if (prefab != null) withPrefab++;
            if (prefab != null && prefab.TryGetComponent(out Zombera.AI.ZombieController _)) withController++;

            sb.AppendLine("  " + zombieType.name + " -> " + (prefab != null ? prefab.name : "(none)") +
                          "  [" + path + "]");
        }

        sb.AppendLine();
        sb.AppendLine("types: " + guids.Length + ", with prefab: " + withPrefab +
                      ", with ZombieController: " + withController);

        var report = sb.ToString();

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
        File.WriteAllText(ReportPath, report);
        Debug.Log("[ZombieWiringStep]\n" + report);

        return report;
    }
}
