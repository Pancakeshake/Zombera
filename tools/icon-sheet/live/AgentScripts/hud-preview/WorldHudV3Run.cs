// Entry points for the v3 HUD skin, run from OUTSIDE Assets so this file triggers no project recompile:
//     unity command run_script --file AgentScripts/hud-preview/WorldHudV3Run.cs --entry WorldHudV3Run.DryRun --project-path A:/Zombera
//
// The work lives in Assets/Editor/HudPreview (assembly Zombera.Editor); this file only forwards to it.
using Zombera.Editor.HudPreview;

public static class WorldHudV3Run
{
    /// <summary>Loads the prefab, computes every v3 change and writes dryrun_unity.txt without saving.</summary>
    public static string DryRun()
    {
        return WorldHudV3Skin.DryRun();
    }

    /// <summary>Applies the v3 skin, backing up the prefab text before saving.</summary>
    public static string Apply()
    {
        return WorldHudV3Skin.Apply();
    }

    /// <summary>
    ///     Renders the live HUD prefab from a throwaway additive scene to
    ///     artifacts/icon-sheet/live/unity_live_1920x1080.png (1920x1080, #16171C clear).
    /// </summary>
    public static string CaptureLive()
    {
        return WorldHudV3Capture.CaptureLive();
    }
}
