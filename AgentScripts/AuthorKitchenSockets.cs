using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Drives <c>SnapSocketAuthoringTool</c> headlessly: authors the sockets, then re-reads the saved assets
///     and prints what actually landed on disk. Writes artifacts/kitchen-sockets.txt.
/// </summary>
public static class AuthorKitchenSockets
{
    private const string OutFile = "artifacts/kitchen-sockets.txt";
    private const string AuthoringFile = "artifacts/kitchen-sockets-authoring.txt";

    public static string Run()
    {
        var authoring = Zombera.Editor.SnapSocketAuthoringTool.Run();

        // Re-read from the AssetDatabase so this reports what was SAVED, not what was in memory.
        var verify = Zombera.Editor.SnapSocketAuthoringTool.DescribeAll();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, verify);
        File.WriteAllText(AuthoringFile, authoring);

        return verify;
    }
}
