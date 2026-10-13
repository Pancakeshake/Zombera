using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Opens the Build Prop Placement tool through its front-door menu handler and reports what the window
///     resolved, so "does the menu entry work" is answered without a human clicking it.
/// </summary>
public static class VerifyPropPlacementWindow
{
    public static string Run()
    {
        var sb = new StringBuilder(1024);

        // Through the menu handler, which is what the Zombera menu calls.
        ZomberaMainDevelopmentToolsMenu.OpenBuildPropPlacement();

        var window = EditorWindow.GetWindow<BuildPropPlacementWindow>(false, "Build Prop Placement", false);
        sb.AppendLine(window == null ? "window: NULL" : "window: " + window.GetType().Name);
        sb.AppendLine("titleContent: " + (window == null ? "-" : window.titleContent.text));
        sb.AppendLine("minSize: " + (window == null ? "-" : window.minSize.ToString()));

        // The panel is private; its restored state is what matters, so report the prefs it reads.
        sb.AppendLine("saved prefab: " + EditorPrefs.GetString("Zombera.PropPlacement.Prefab", "(none)"));
        sb.AppendLine("saved palette: " + EditorPrefs.GetString("Zombera.PropPlacement.Palette", "(none)"));

        // And confirm the tool's own entry points still resolve from this assembly.
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset");
        sb.AppendLine("bathroom palette: " + (palette == null ? "MISSING" : palette.name +
            " rooms=" + palette.roomTypeName + " props=" + palette.entries.Count +
            " problems=" + palette.Validate().Count));

        window?.Close();
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
