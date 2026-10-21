// CleanJawBackup.cs
// Remove the .jawbak left beside the female T-pose once the fix is verified.
//
// The backup existed so the jaw correction had a one-call revert path while it was being tested. It is now
// verified, and the asset is version-controlled, so git is the correct revert path - a stray `.jawbak` under
// Assets/ is just something Unity will import as an unknown DefaultAsset.
//
// Run:
//   unity command run_script --file AgentScripts/CleanJawBackup.cs --entry CleanJawBackup.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;

public static class CleanJawBackup
{
    public static string Run()
    {
        var root = Path.GetDirectoryName(UnityEngine.Application.dataPath);
        var removed = 0;
        if (string.IsNullOrEmpty(root))
            return "no project root";

        string[] patterns = { "*.jawbak", "*.mouthbak", "*.recessbak" };
        for (var p = 0; p < patterns.Length; p++)
        {
            var files = Directory.GetFiles(root, patterns[p], SearchOption.AllDirectories);
            for (var i = 0; i < files.Length; i++)
            {
                File.Delete(files[i]);
                removed++;
            }
        }

        AssetDatabase.Refresh();
        return "removed " + removed + " backup file(s)";
    }
}
