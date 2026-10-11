// Queues nothing: generates ONE 3x3 Residential 1-Bedroom building from the live generator
// window's own settings (so the kit, archetype library and room settings are exactly what the
// user's button uses), then reports what landed and where.
//
// Generation exceeds the CLI's 30 s main-thread cap, so this may return "400 Bad Request" while the
// work continues. Read the result from Editor.log / artifacts/house-plan-*.txt, not from the reply.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class GenOne3x3
{
    public static string Run()
    {
        var sb = new StringBuilder();

        // The live window holds the user's real configuration; a fresh instance would be defaults.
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
        if (field == null) return "FAILED: _settings field not found";

        var settings = field.GetValue(live) as Zombera.Editor.GeneratorSettings;
        if (settings == null) return "FAILED: _settings was null";

        sb.Append("settings from live window:\n");
        sb.Append("  category=").Append(settings.BuildingCategoryOverride)
          .Append(" fixedW=").Append(settings.FixedWidthCells)
          .Append(" fixedD=").Append(settings.FixedDepthCells)
          .Append(" floors=").Append(settings.FloorCount)
          .Append(" template=").Append(settings.SelectedTemplateIndex)
          .Append(" library=").Append(settings.ArchetypeLibrary != null ? settings.ArchetypeLibrary.name : "null")
          .Append(" roomSettings=").Append(settings.RoomSettings != null ? settings.RoomSettings.name : "null")
          .Append(" useManual=").Append(settings.UseManualGeneration)
          .Append(" seed=").Append(settings.UseFixedRandomSeed ? settings.RandomSeed.ToString() : "random")
          .Append('\n');

        var path = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.Generate(settings);
        sb.Append("Generate returned: ").Append(path ?? "(null)").Append('\n');
        return sb.ToString();
    }
}
