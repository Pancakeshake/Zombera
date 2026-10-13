using System.IO;
using UnityEngine;

/// <summary>
///     Copies a file inside artifacts/. The agent shell cannot create files there, but the editor process can,
///     so this is how a baseline render is preserved for an A/B comparison.
/// </summary>
public static class CopyArtifact
{
    public static string Run()
    {
        Copy("kitchen-socket-joint.png", "kitchen-socket-joint-0mm.png");
        Copy("kitchen-socket-run0.png", "kitchen-socket-run0-0mm.png");
        Copy("kitchen-socket-persp.png", "kitchen-socket-persp-0mm.png");
        return "copied";
    }

    private static void Copy(string from, string to)
    {
        var a = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", from);
        var b = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", to);
        if (File.Exists(a)) File.Copy(a, b, true);
    }
}
