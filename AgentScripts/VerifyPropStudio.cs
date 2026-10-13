using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

/// <summary>
///     Drives the Prop Studio path end to end: records the scene that was open, stages a building, and
///     reports which scene the instance landed in and what the studio scene contains. Answers "did it create
///     the studio, and did the prefab actually go there" without a human watching the hierarchy.
/// </summary>
public static class VerifyPropStudio
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(2048);

        var before = SceneManager.GetActiveScene();
        sb.AppendLine($"before: scene='{before.name}' path='{before.path}' loaded={SceneManager.sceneCount}");
        sb.AppendLine($"studio scene exists on disk: {System.IO.File.Exists(PropStudioScene.ScenePath)}");

        // Remember the setup so the caller's editor is left as it was found.
        var setup = EditorSceneManager.GetSceneManagerSetup();

        try
        {
            var session = RoomPropPlacementTool.Stage(
                Building, RoomPropPlacementTool.DefaultCellSize, true, out var studioMessage);

            sb.AppendLine();
            sb.AppendLine("studioMessage: " + studioMessage);
            sb.AppendLine("session: " + (session?.Root == null ? "NULL" : session.Root.name));

            var now = SceneManager.GetActiveScene();
            sb.AppendLine($"after:  scene='{now.name}' path='{now.path}'");
            sb.AppendLine($"IsOpen (studio is active): {PropStudioScene.IsOpen}");
            sb.AppendLine($"studio scene exists on disk: {System.IO.File.Exists(PropStudioScene.ScenePath)}");
            sb.AppendLine($"rooms found: {(session == null ? -1 : session.Rooms.Count)}");

            if (session?.Root != null)
            {
                sb.AppendLine($"staged root scene: '{session.Root.scene.name}' " +
                              $"path='{session.Root.scene.path}'");
                sb.AppendLine($"staged root is in the active scene: " +
                              $"{session.Root.scene == now}");
            }

            sb.AppendLine();
            sb.AppendLine($"root objects in '{now.name}':");
            var roots = now.GetRootGameObjects();
            foreach (var go in roots)
                sb.AppendLine($"  {go.name}  ({go.GetComponentsInChildren<Transform>(true).Length} transforms)");

            // Re-stage to prove the previous copy is replaced rather than accumulated.
            var second = RoomPropPlacementTool.Stage(
                Building, RoomPropPlacementTool.DefaultCellSize, true, out _);
            sb.AppendLine();
            sb.AppendLine("after re-stage:");
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects())
                sb.AppendLine($"  {go.name}");

            Debug.Log(sb.ToString());
            return sb.ToString();
        }
        finally
        {
            // Put the editor's scene setup back the way it was — but only if there WAS one. A fresh editor
            // can have no scene loaded at all, and restoring an empty setup throws rather than no-opping.
            var changed = true;
            try { changed = setup.Length > 1; }
            catch { changed = false; }

            if (changed)
                EditorSceneManager.RestoreSceneManagerSetup(setup);

            SceneDirtiness.ClearForTests("after prop studio verification");
        }
    }
}
