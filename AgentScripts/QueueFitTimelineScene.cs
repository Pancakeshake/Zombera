// QueueFitTimelineScene.cs
// Queues the in-scene fit line-up using artifacts/jobs/timeline-params.txt. Parameters travel through a file because
// run_script executes inside the running Editor and a path cannot be passed safely on the command line.
using System.IO;
using Zombera.Editor;

public static class QueueFitTimelineScene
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

        return UmaFitTimelineScene.QueueBuild(mesh, label, race, category);
    }
}
