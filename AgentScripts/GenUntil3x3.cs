// Generates up to N buildings with the live window's settings and reports, per run, the grid and
// the arch anchors from the ledgers that generation just wrote. Runs until it has seen a 3x3
// (the footprint the template rolls is random), so the arch fix can be checked on the exact case
// the user reported.
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class GenUntil3x3
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var windowType = System.Type.GetType(
            "Zombera.Editor.ModularSingleLevelHouseGeneratorWindow, Zombera.Editor");
        EditorWindow live = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(windowType))
        {
            live = o as EditorWindow;
            if (live != null) break;
        }

        if (live == null) return "FAILED: no live generator window open";

        var field = windowType.GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic);
        var settings = field != null ? field.GetValue(live) as Zombera.Editor.GeneratorSettings : null;
        if (settings == null) return "FAILED: _settings was null";

        for (var i = 0; i < 4; i++)
        {
            var path = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.Generate(settings);
            var name = string.IsNullOrEmpty(path) ? "(null)" : Path.GetFileNameWithoutExtension(path);
            sb.Append("run ").Append(i).Append(": ").Append(name).Append('\n');

            var ledger = "artifacts/house-plan-" + name + ".txt";
            if (!File.Exists(ledger))
            {
                sb.Append("   (no ledger at ").Append(ledger).Append(")\n");
                continue;
            }

            foreach (var line in File.ReadLines(ledger))
            {
                if (line.StartsWith("L0 grid=")
                    || line.StartsWith("  archGeometry")
                    || line.StartsWith("  unplannedEdge")
                    || line.StartsWith("  ruleGaveWay  rule=wallRestoredNoSpan"))
                    sb.Append("   ").Append(line.Trim()).Append('\n');
            }

            if (name.Contains("3x3")) break;
        }

        return sb.ToString();
    }
}
