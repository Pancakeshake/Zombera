// Generates ONE building at a forced 3x3 footprint using the live window's own settings for
// everything else (template, kit, room settings, skin), so the 3x3 defect can be reproduced on
// demand instead of waiting for the template's random footprint roll to land on it.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class GenFixed3x3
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

        sb.Append("live settings: manual=").Append(settings.UseManualGeneration)
          .Append(" w=").Append(settings.FixedWidthCells)
          .Append(" d=").Append(settings.FixedDepthCells)
          .Append(" floors=").Append(settings.FloorCount)
          .Append(" tmpl=").Append(settings.SelectedTemplateIndex)
          .Append(" cat=").Append(settings.BuildingCategoryOverride)
          .Append(" rooms=").Append(settings.MinRoomsPerFloor).Append('-').Append(settings.MaxRoomsPerFloor)
          .Append('\n');

        // Force the footprint. The template supplies the room slots; the size is ours.
        settings.UseManualGeneration = true;
        settings.FixedWidthCells = 3;
        settings.FixedDepthCells = 3;
        settings.FloorCount = 1;

        sb.Append("forced to 3x3\n");

        var path = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.Generate(settings);
        sb.Append("Generate returned: ").Append(path ?? "(null)").Append('\n');
        return sb.ToString();
    }
}
