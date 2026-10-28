// Entry points for the HUD preview, run from OUTSIDE Assets so nothing here triggers a project recompile:
//     unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Cut --project-path A:/Zombera
//
// The work lives in Assets/Editor/HudPreview (assembly Zombera.Editor); this file only forwards to it, which is
// why it can be dropped in by hand and deleted again without a compile of its own.
using System.Text;
using Zombera.Editor.HudPreview;

public static class HudPreviewRun
{
    /// <summary>Cuts every sheet in tools/icon-sheet/sheets.json and verifies each against the offline cut.</summary>
    public static string Cut()
    {
        return HudPreviewSpriteCutter.Cut();
    }

    /// <summary>Builds the preview canvas and saves it as a prefab.</summary>
    public static string Build()
    {
        return HudPreviewBuilder.SavePrefab();
    }

    /// <summary>Renders the saved prefab at 1672x940 and 1920x1080.</summary>
    public static string Capture()
    {
        return HudPreviewCapture.CaptureAll();
    }

    /// <summary>Renders at 1672x940 with the prefab's Dialogue group active.</summary>
    public static string CaptureDialogue()
    {
        return HudPreviewCapture.CaptureDialogue(null);
    }

    /// <summary>Cut, Build and Capture in order, returning all three summaries.</summary>
    public static string All()
    {
        var report = new StringBuilder(2048);
        report.AppendLine(Cut());
        report.AppendLine(Build());
        report.AppendLine(Capture());
        return report.ToString();
    }
}
