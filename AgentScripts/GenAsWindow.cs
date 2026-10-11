// Generates ONE building using the LIVE window's settings, exactly as the Generate button does — no
// footprint pinning, no seed forcing. Reports the footprint the template rolled, which is the check
// that the axes are unpinned again.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class GenAsWindow
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var windowType = System.Type.GetType(
            "Zombera.Editor.ModularSingleLevelHouseGeneratorWindow, Zombera.Editor");
        if (windowType == null) return "FAILED: window type not found";

        EditorWindow live = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(windowType))
        {
            live = o as EditorWindow;
            if (live != null) break;
        }

        if (live == null) return "FAILED: no live generator window open";

        var field = windowType.GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic);
        var s = field != null ? field.GetValue(live) as Zombera.Editor.GeneratorSettings : null;
        if (s == null) return "FAILED: _settings was null";

        sb.Append("settings: manual=").Append(s.UseManualGeneration)
          .Append(" fixedW=").Append(s.FixedWidthCells)
          .Append(" fixedD=").Append(s.FixedDepthCells)
          .Append(" seedFixed=").Append(s.UseFixedRandomSeed)
          .Append('\n');

        var path = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.Generate(s);
        sb.Append("generated: ").Append(path ?? "(null)").Append('\n');
        return sb.ToString();
    }
}
