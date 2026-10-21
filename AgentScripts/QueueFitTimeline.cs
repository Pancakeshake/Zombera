// QueueFitTimeline.cs
// Queues the per-pass fit timeline. Parameters come from a file because run_script executes inside the running Editor and a
// path with slashes cannot be passed safely on the command line (embedded quotes are stripped before Unity sees the arg).
using System.IO;
using Zombera.Editor;

public static class QueueFitTimeline
{
    private const string ParamsPath = @"A:\Zombera\artifacts\jobs\timeline-params.txt";

    public static string Run()
    {
        if (!File.Exists(ParamsPath)) return "refused: no parameter file at " + ParamsPath;

        var mesh = "";
        var label = "shirt";
        var race = "HumanMale";
        var category = "Chest";

        foreach (var line in File.ReadAllLines(ParamsPath))
        {
            var split = line.IndexOf('=');
            if (split <= 0) continue;

            var key = line.Substring(0, split).Trim();
            var value = line.Substring(split + 1).Trim();

            switch (key)
            {
                case "mesh": mesh = value; break;
                case "label": label = value; break;
                case "race": race = value; break;
                case "category": category = value; break;
            }
        }

        if (string.IsNullOrEmpty(mesh)) return "refused: mesh= is missing";

        return UmaWornPreviewJob.QueueTimeline(mesh, label, race, category);
    }
}
