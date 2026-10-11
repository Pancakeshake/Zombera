// Reports the LIVE generator window's footprint settings, then restores the axis-pinning that a
// verification probe set earlier in this session (UseManualGeneration / FixedWidthCells /
// FixedDepthCells), so the window's footprint controls are unblocked again.
//
// Idempotent: safe to run more than once. Prints before and after, plus the active template's own
// footprint range, so the range the window will now roll is visible.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class RestoreFootprintSettings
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

        sb.Append("BEFORE: manual=").Append(s.UseManualGeneration)
          .Append(" fixedW=").Append(s.FixedWidthCells)
          .Append(" fixedD=").Append(s.FixedDepthCells)
          .Append(" floors=").Append(s.FloorCount)
          .Append(" minCells=").Append(s.MinCells)
          .Append(" maxCells=").Append(s.MaxCells)
          .Append('\n');

        // The state the probe overwrote: axes unpinned, so the template's range decides.
        s.UseManualGeneration = false;
        s.FixedWidthCells = 0;
        s.FixedDepthCells = 0;
        if (s.FloorCount < 1) s.FloorCount = 1;

        // ...and the RANDOM SEED, which a seeded verification probe also pinned. The 10-10 12:14 bulk
        // run produced several buildings on the SAME footprint with _2/_3 suffixes — that is only
        // possible with a random seed, so random is this session's own prior state.
        s.UseFixedRandomSeed = false;

        sb.Append("AFTER : manual=").Append(s.UseManualGeneration)
          .Append(" fixedW=").Append(s.FixedWidthCells)
          .Append(" fixedD=").Append(s.FixedDepthCells)
          .Append(" floors=").Append(s.FloorCount)
          .Append(" seedFixed=").Append(s.UseFixedRandomSeed)
          .Append('\n');

        // What the window will roll now.
        var lib = s.ArchetypeLibrary;
        var options = lib != null ? lib.GetTemplatesForLotType(s.BuildingCategoryOverride) : null;
        if (options != null && options.Length > 0 && s.SelectedTemplateIndex >= 0
            && s.SelectedTemplateIndex < options.Length)
        {
            var tpl = options[s.SelectedTemplateIndex];
            sb.Append("template '").Append(tpl.DisplayName)
              .Append("' footprint W ").Append(tpl.MinFootprintWidth).Append('-').Append(tpl.MaxFootprintWidth)
              .Append("  D ").Append(tpl.MinFootprintDepth > 0 ? tpl.MinFootprintDepth : tpl.MinFootprintWidth)
              .Append('-').Append(tpl.MaxFootprintDepth > 0 ? tpl.MaxFootprintDepth : tpl.MaxFootprintWidth)
              .Append("  (").Append(options.Length).Append(" templates for ")
              .Append(s.BuildingCategoryOverride).Append(")\n");
        }
        else
        {
            sb.Append("(no ArchetypeLibrary/template resolved; unconstrained minCells-maxCells ")
              .Append(s.MinCells).Append('-').Append(s.MaxCells).Append(" applies)\n");
        }

        // The window redraws on its own next update; this just nudges the editor to run it promptly.
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        sb.Append("views repainted\n");
        return sb.ToString();
    }
}
