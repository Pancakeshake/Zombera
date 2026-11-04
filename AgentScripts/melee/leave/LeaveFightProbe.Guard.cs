// LeaveFightProbe.Guard.cs - the one decision that keeps a no-recorder Collect from overwriting the
// real report. Pure C# with no Unity dependency so the SAME source is compiled into the probe and into
// the offline check under A:\ZomberaTemp\melee-p8\no-overwrite. run_script compiles a fresh assembly
// per call, so a Collect that has no recorder must write nothing.
public static class LeaveFightProbeGuard
{
    /// <summary>True only when THIS assembly owns a run that may write a report.</summary>
    public static bool ShouldCollect(bool recording, float startedAt, bool stopped)
    {
        return recording || (startedAt > 0f && !stopped);
    }
}
