// Opens the generator window so its OnGUI runs, which is the only way to exercise the step readout.
//
// The readout is drawn with GUILayout/EditorGUI, so it cannot be called outside OnGUI — invoking it directly
// throws. Opening the window and letting the editor repaint it is the real test: if a ProgressBar rect or a
// layout call is wrong, Unity logs the exception against ModularSingleLevelHouseGeneratorWindow.
//
// Read-only. Writes artifacts/timings-window.txt.
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeTimingsWindow
{
    public static string Run()
    {
        var windowType = typeof(ModularSingleLevelHouseGeneratorWindow);
        var window = EditorWindow.GetWindow(windowType, false, "Modular House Generator", true);

        window.Show();
        window.Repaint();

        var sb = new StringBuilder(512);
        sb.AppendLine($"window type   : {windowType.FullName}");
        sb.AppendLine($"opened        : {window != null}");

        // The readout is drawn from these two; both must exist or the draw silently does nothing.
        var draw = typeof(ModularSingleLevelHouseGeneratorTool).GetMethod(
            "DrawGenerationTimings", BindingFlags.NonPublic | BindingFlags.Static);
        var timings = typeof(ModularSingleLevelHouseGeneratorTool).GetField(
            "_generationTimings", BindingFlags.NonPublic | BindingFlags.Static);

        sb.AppendLine($"draw method   : {(draw != null ? "found" : "MISSING")}");

        if (timings?.GetValue(null) is System.Collections.ICollection list)
        {
            sb.AppendLine($"recorded steps: {list.Count}");
            sb.AppendLine(list.Count > 0
                ? "OK: the readout has steps to draw. Any OnGUI exception appears in the console."
                : "NOTE: no steps recorded yet — press Generate prefab once, then reopen.");
        }
        else
        {
            sb.AppendLine("recorded steps: FIELD NOT FOUND");
        }

        var text = sb.ToString();
        System.IO.File.WriteAllText("artifacts/timings-window.txt", text);
        return text;
    }
}
