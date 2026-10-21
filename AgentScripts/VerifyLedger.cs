// VerifyLedger.cs — behavioural test of LoadingStepLedger, which is pure C# with no UnityEngine
// dependency, so it can be exercised directly without entering play mode.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using Zombera.UI.Menus;

public static class VerifyLedger
{
    public static object Run()
    {
        var builder = new StringBuilder();
        var ledger = new LoadingStepLedger();

        // A step that runs, then is superseded.
        ledger.Reset("Loading world scene", 0f);
        ledger.Begin("Preparing world data", 21.4f);

        builder.AppendLine("after 1 step, completed = [" + ledger.DescribeCompleted().Replace("\n", " | ") + "]");
        builder.AppendLine("current = '" + ledger.Current + "'");

        // Re-asserting the SAME label must not split the step.
        ledger.Begin("Preparing world data", 22.0f);
        builder.AppendLine("re-assert same label -> completed count unchanged = " +
                           (ledger.DescribeCompleted().Split('\n').Length) + " line(s)");

        ledger.SetDetail("activating...");
        builder.AppendLine("describe @27.0s = '" + ledger.DescribeCurrent(27.0f) + "'");

        // A step shorter than the recording floor must be dropped, not clutter the list.
        ledger.Begin("flicker", 27.0f);
        ledger.Begin("next", 27.1f);
        builder.AppendLine("after a 0.1s step, completed = [" + ledger.DescribeCompleted().Replace("\n", " | ") + "]");

        // Cap: more steps than MaxCompletedLines must drop the oldest.
        var t = 30f;
        for (var i = 0; i < 8; i++)
        {
            t += 2f;
            ledger.Begin("step" + i, t);
        }

        var lines = ledger.DescribeCompleted().Split('\n');
        builder.AppendLine("after 8 more steps, lines=" + lines.Length +
                           " (cap " + LoadingStepLedger.MaxCompletedLines + ")");
        builder.AppendLine("newest first = '" + lines[0] + "'");

        // Reset must clear, so one load cannot inherit another's steps.
        ledger.Reset("fresh", 100f);
        builder.AppendLine("after reset, completed empty=" + (ledger.DescribeCompleted().Length == 0));

        // TOTAL load time: sub-minute, past-a-minute, and it must keep counting across a step change.
        var total = new LoadingStepLedger();
        total.Reset("start", 0f);
        builder.AppendLine("total @13.2s  = '" + total.DescribeTotal(13.2f) + "'");
        total.Begin("next step", 60f);
        builder.AppendLine("total @120.0s after a step change = '" + total.DescribeTotal(120f) + "'");
        builder.AppendLine("step  @120.0s = '" + total.DescribeCurrent(120f) + "'");
        total.Begin("third", 100f);
        builder.AppendLine("total @370.5s = '" + total.DescribeTotal(370.5f) + "'");

        return builder.ToString();
    }
}
