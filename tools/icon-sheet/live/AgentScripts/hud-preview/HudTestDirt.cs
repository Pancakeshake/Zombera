// Clears in-memory scene dirtiness around the HUD EditMode test run (AGENTS.md section 9: before AND after),
// so the Test Runner never offers to save a scene. Run via:
//     unity command run_script --file AgentScripts/hud-preview/HudTestDirt.cs --entry HudTestDirt.Before --project-path A:/Zombera
public static class HudTestDirt
{
    public static string Before()
    {
        Zombera.Editor.SceneDirtiness.ClearForTests("before HUD v3 tests");
        return "cleared before HUD tests";
    }

    public static string After()
    {
        Zombera.Editor.SceneDirtiness.ClearForTests("after HUD v3 tests");
        return "cleared after HUD tests";
    }
}
