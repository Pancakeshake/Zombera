// QueueWornPreviewParams.cs
// Queues the worn preview for a recipe named in artifacts/jobs/preview-params.txt, so one compiled entry point renders any
// item. The parameters travel through a file because run_script executes inside the running Editor and cannot see the
// caller's environment; embedded quotes are stripped from command arguments, so the path cannot be passed on the command
// line either.
using System.IO;
using Zombera.Editor;

public static class QueueWornPreviewParams
{
    private const string ParamsPath = @"A:\Zombera\artifacts\jobs\preview-params.txt";

    public static string Run()
    {
        if (!File.Exists(ParamsPath)) return "refused: no parameter file at " + ParamsPath;

        var recipe = "";
        var race = "HumanMale";

        foreach (var line in File.ReadAllLines(ParamsPath))
        {
            var split = line.IndexOf('=');
            if (split <= 0) continue;

            var key = line.Substring(0, split).Trim();
            var value = line.Substring(split + 1).Trim();

            if (key == "recipe") recipe = value;
            else if (key == "race") race = value;
        }

        if (string.IsNullOrEmpty(recipe)) return "refused: recipe= is missing";

        return UmaWornPreviewJob.Queue(recipe, race);
    }
}
