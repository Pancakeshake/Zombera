// Arms one Boot play-test (30 s settle) that STAYS in play mode, so SfxProbe.Smoke / SfxProbe.Dump can read the live
// SfxService afterwards. End it with PlayTestHarness.Abort().
public static class ArmSfxCheck
{
    public static string Run()
    {
        return Zombera.Editor.PlayTest.PlayTestHarness.Arm("sfx", 30, false, false, false, true);
    }

    /// <summary>60 s settle so traffic and the street crowd have time to spawn before the probe reads the log.</summary>
    public static string RunLong()
    {
        return Zombera.Editor.PlayTest.PlayTestHarness.Arm("sfx-long", 60, false, false, false, true);
    }

    public static string Abort()
    {
        return Zombera.Editor.PlayTest.PlayTestHarness.Abort();
    }
}
