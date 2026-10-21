// CensusRun.cs — queues SceneTypeCensusJob. Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).
// A queued job is used rather than an inline scan because the census walks ~200,000 objects and would exceed
// the 30 s main-thread budget of a direct tool call (AGENTS.md section 9).

using Zombera.Editor.Diagnostics;

public static class CensusRun
{
    public static object Run()
    {
        return SceneTypeCensusJob.Queue();
    }
}
