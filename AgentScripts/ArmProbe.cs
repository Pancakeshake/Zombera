// ArmProbe.cs — enables the load-timeline probe, then arms ONE perfTrace play run.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2). Also prints the pre-arm state so a refusal
// (PlayTestHarness requires Boot as the only open scene) is visible rather than silent.

using System.Text;
using Zombera.Editor.Diagnostics;
using Zombera.Editor.PlayTest;

public static class ArmProbe
{
    public static object Run()
    {
        var builder = new StringBuilder();

        builder.AppendLine("=== probe ===");
        builder.AppendLine(LoadTimelineProbe.Enable());

        builder.AppendLine("=== harness before ===");
        builder.AppendLine(PlayTestHarness.Status());

        builder.AppendLine("=== max play seconds ===");
        builder.AppendLine(PlayTestRecorder.SetMaxPlaySeconds(900d));

        builder.AppendLine("=== arm (perfTrace) ===");
        builder.AppendLine(PlayTestHarness.ArmPerfTrace());

        builder.AppendLine("=== harness after ===");
        builder.AppendLine(PlayTestHarness.Status());

        builder.AppendLine("=== probe after ===");
        builder.AppendLine(LoadTimelineProbe.Status());

        return builder.ToString();
    }
}
