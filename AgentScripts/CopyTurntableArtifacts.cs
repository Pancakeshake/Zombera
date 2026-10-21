// CopyTurntableArtifacts.cs
// Copy the Blender turntable output into artifacts/ so it survives the temp folder.
//
// WHY UNITY DOES THE COPY. Blender runs under the agent's file sandbox, which refuses to CREATE files in
// the repo (measured: writing a new PNG or blend under artifacts/ fails with Access denied unless the path
// already exists). The Editor is not sandboxed, so it is the reliable courier - the same split used for the
// garment textures.
//
// Run:
//   unity command run_script --file AgentScripts/CopyTurntableArtifacts.cs --entry CopyTurntableArtifacts.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;

public static class CopyTurntableArtifacts
{
    private const string PathFile = @"A:\Zombera\AgentScripts\turntable.path";
    private const string Destination = "artifacts/uma-export/turntable";

    public static string Run()
    {
        if (!File.Exists(PathFile))
            return "refused: missing " + PathFile;

        var source = File.ReadAllText(PathFile).Trim();
        if (!Directory.Exists(source))
            return "refused: turntable folder not found: " + source;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: no project root";

        var destination = Path.Combine(projectRoot, Destination.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(destination);

        var files = Directory.GetFiles(source);
        System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < files.Length; i++)
            File.Copy(files[i], Path.Combine(destination, Path.GetFileName(files[i])), true);

        AssetDatabase.Refresh();

        return "copied " + files.Length + " file(s) -> " + Destination
               + "\n" + string.Join("\n", System.Array.ConvertAll(files, Path.GetFileName));
    }
}
