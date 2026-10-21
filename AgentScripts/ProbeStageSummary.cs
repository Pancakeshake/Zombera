// ProbeStageSummary.cs
// Prints exactly what the bar view reads, in the order it will draw it - so the layout can be checked without screenshotting
// an EditorWindow (which Unity cannot do from the CLI).
using System.Text;
using Zombera.Editor;

public static class ProbeStageSummary
{
    public static string Run()
    {
        var steps = ItemPipelineBatch.ReadStageSummary();
        var descriptors = UmaContentPipelineRegistry.Stages;

        var text = new StringBuilder();
        text.AppendLine("registry stages: " + descriptors.Count + ", recorded steps: " + steps.Count);

        long sum = 0;
        for (var i = 0; i < steps.Count; i++) sum += steps[i].Milliseconds;
        text.AppendLine("total across recorded stages: " + sum + " ms");
        text.AppendLine();

        // Reproduce the window's ordering: duration descending, not-run last.
        for (var i = 0; i < descriptors.Count; i++)
        {
            var step = steps.Find(s => s.Stage == descriptors[i].Id);
            var ms = step == null ? -1 : step.Milliseconds;
            text.AppendLine("  " + descriptors[i].Id.ToString().PadRight(18) + (step == null ? "(not run)" : ms + " ms"));
        }

        text.AppendLine();
        text.AppendLine("=== as drawn (longest first) ===");
        var ordered = new System.Collections.Generic.List<(string Name, long Ms)>();
        for (var i = 0; i < descriptors.Count; i++)
        {
            var step = steps.Find(s => s.Stage == descriptors[i].Id);
            ordered.Add((descriptors[i].DisplayName, step == null ? -1 : step.Milliseconds));
        }

        ordered.Sort((a, b) => b.Ms.CompareTo(a.Ms));

        for (var i = 0; i < ordered.Count; i++)
        {
            var share = ordered[i].Ms <= 0 || sum <= 0 ? 0f : 100f * ordered[i].Ms / sum;
            text.AppendLine("  " + (ordered[i].Ms < 0 ? "(not run)" : ordered[i].Ms + " ms").PadRight(12) +
                            share.ToString("F1").PadLeft(6) + "%   " + ordered[i].Name);
        }

        return text.ToString();
    }
}
