// Isolates why EditorSceneManager.SaveScene refuses to write KitchenSocketSnapTest.unity while the editor has
// that scene open. Reports each condition separately instead of guessing.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DiagnoseSceneSave
{
    private const string Target = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketSnapTest.unity";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var full = Path.Combine(Directory.GetCurrentDirectory(), Target);

        sb.AppendLine($"target exists={File.Exists(full)}");
        if (File.Exists(full))
            sb.AppendLine($"  lastWrite={File.GetLastWriteTime(full):O} bytes={new FileInfo(full).Length}");
        sb.AppendLine($"  readOnly={File.Exists(full) && new FileInfo(full).IsReadOnly}");

        sb.AppendLine($"scenes open={SceneManager.sceneCount}");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            sb.AppendLine($"  [{i}] '{s.name}' path='{s.path}' loaded={s.isLoaded} dirty={s.isDirty}");
        }

        var byPath = SceneManager.GetSceneByPath(Target);
        sb.AppendLine($"GetSceneByPath valid={byPath.IsValid()} loaded={(byPath.IsValid() && byPath.isLoaded)}");

        // Close it if present, then try a save with nothing loaded at that path.
        if (byPath.IsValid() && byPath.isLoaded)
        {
            var closed = EditorSceneManager.CloseScene(byPath, true);
            sb.AppendLine($"CloseScene -> {closed}");
        }

        sb.AppendLine($"after close: scenes open={SceneManager.sceneCount}");
        var stillThere = SceneManager.GetSceneByPath(Target);
        sb.AppendLine($"after close: GetSceneByPath valid={stillThere.IsValid()}");

        // A trivial scene saved to the same path, to see whether the path itself is the problem.
        var probe = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        EditorSceneManager.MarkSceneDirty(probe);

        var saved = EditorSceneManager.SaveScene(probe, Target);
        sb.AppendLine($"probe SaveScene -> {saved}");

        if (File.Exists(full))
            sb.AppendLine($"  lastWrite now={File.GetLastWriteTime(full):O} bytes={new FileInfo(full).Length}");

        sb.AppendLine($"probe scene path='{probe.path}' name='{probe.name}'");

        EditorSceneManager.CloseScene(probe, true);
        return sb.ToString();
    }
}
