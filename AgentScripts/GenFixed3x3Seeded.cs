// Reproducible counterpart to GenFixed3x3: forces a 3x3 footprint AND a fixed random seed, so the
// same building comes out every run. Without the seed, two runs produce different room layouts and
// no before/after comparison of a piece change is valid.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class GenFixed3x3Seeded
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
        var settings = field != null ? field.GetValue(live) as Zombera.Editor.GeneratorSettings : null;
        if (settings == null) return "FAILED: _settings was null";

        settings.UseManualGeneration = true;
        settings.FixedWidthCells = 3;
        settings.FixedDepthCells = 3;
        settings.FloorCount = 1;

        // The whole point: same seed, same building, every run.
        settings.UseFixedRandomSeed = true;
        settings.RandomSeed = 20261111;

        sb.Append("forced 3x3, seed=").Append(settings.RandomSeed).Append('\n');

        var path = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.Generate(settings);
        sb.Append("Generate returned: ").Append(path ?? "(null)").Append('\n');
        return sb.ToString();
    }
}
