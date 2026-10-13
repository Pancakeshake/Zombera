// Reads the appliance's transform from the ALREADY-OPEN scene, so a hand-made move that has not been saved is not
// thrown away by reopening the scene from disk.
//
// Edge case 4 of this session: EditorSceneManager.OpenScene in Single mode discards in-memory edits. The user has
// moved the fridge by hand and asked what it needs; reading it from disk would answer a question about the
// previous state and silently destroy the one being asked about.
//
// Read-only. Writes artifacts/appliance-hand-position.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ReadHandPosition
{
    private const string OutFile = "artifacts/appliance-hand-position.txt";

    public static string Run()
    {
        var report = new StringBuilder(4096);

        report.AppendLine("══ OPEN SCENES ══");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            report.AppendLine($"  '{scene.name}' path='{scene.path}' dirty={scene.isDirty} " +
                              $"roots={scene.rootCount}");
        }

        report.AppendLine();

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            // Any scene with content: hardcoding one name silently produced an EMPTY dump when the open scene changed.
            if (scene.rootCount == 0) continue;

            report.AppendLine("══ KITCHEN ROOTS ══");
            foreach (var root in scene.GetRootGameObjects())
            {
                report.AppendLine($"  {root.name}  pos={root.transform.position}  " +
                                  $"rotY={root.transform.eulerAngles.y:F1}");

                // Depth 3 is enough to reach Kitchen/<arm>/<piece>/<appliance>.
                Walk(root.transform, 0, 3, report);
            }
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static void Walk(Transform node, int depth, int max, StringBuilder report)
    {
        if (depth > max) return;

        foreach (Transform child in node)
        {
            var pad = new string(' ', 4 + depth * 2);
            report.AppendLine($"{pad}{child.name,-28} pos=({child.position.x,8:F4}, {child.position.y,8:F4}, " +
                              $"{child.position.z,8:F4})  rotY={child.eulerAngles.y,7:F2}");

            Walk(child, depth + 1, max, report);
        }
    }
}
