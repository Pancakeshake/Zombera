// QueueFitParams.cs
// Queues a fitted-garment run with its inputs read from a parameter file, so one compiled entry point serves every
// subject and two runs differ only in what is being measured.
//
// READ FROM A FILE, NOT FROM ENVIRONMENT VARIABLES. `unity command run_script` executes inside the RUNNING Editor, so
// the environment of the CLI process that sent the request never reaches it - measured: setting ZFIT_MESH before the
// call produced "ZFIT_MESH is not set" from the Editor. Both sides can see the project folder, so the parameters travel
// through artifacts/jobs/fit-params.txt instead.
using System;
using System.IO;
using Zombera.Editor;

public static class QueueFitParams
{
    /// <summary>Written by artifacts/fit-run.ps1, one key=value per line.</summary>
    private const string ParamsPath = @"A:\Zombera\artifacts\jobs\fit-params.txt";

    public static string Run()
    {
        if (!File.Exists(ParamsPath)) return "refused: no parameter file at " + ParamsPath;

        var mesh = "";
        var item = "";
        var slot = "Chest";
        var budget = 0;

        foreach (var line in File.ReadAllLines(ParamsPath))
        {
            var split = line.IndexOf('=');
            if (split <= 0) continue;

            var key = line.Substring(0, split).Trim();
            var value = line.Substring(split + 1).Trim();

            switch (key)
            {
                case "mesh": mesh = value; break;
                case "item": item = value; break;
                case "slot": slot = value; break;
                case "budget": int.TryParse(value, out budget); break;
            }
        }

        if (string.IsNullOrEmpty(mesh)) return "refused: mesh= is missing from " + ParamsPath;
        if (string.IsNullOrEmpty(item)) return "refused: item= is missing from " + ParamsPath;

        return UmaContentPipelineRunner.QueueFittedGarment(mesh, slot, item, "HumanMale", budget, "Verify");
    }
}
