using System.IO;
using UnityEngine;

/// <summary>Runs the sink registration authoring and writes its report.</summary>
public static class AuthorSinkSockets
{
    private const string OutFile = "artifacts/sink-sockets.txt";

    public static string Run()
    {
        var report = Zombera.Editor.SinkSocketAuthoringTool.Run();
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report);
        return report;
    }
}
