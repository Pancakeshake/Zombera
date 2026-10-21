// OpenFittingScene.cs
// Opens the Clothes Fitting scene as an EditorJobQueue JOB.
//
// WHY A JOB AND NOT A run_script BODY. Scene surgery in a pipeline command is what crashed this editor earlier
// (NewScene in a run_script left the pipeline server awaiting a scene that was being destroyed), and doing
// OpenScene there afterwards silently did nothing at all - the editor stayed on World while the call reported no
// error. A job runs from EditorApplication.update with no request in flight, which is the difference.
//
// Refuses when any open scene is dirty: Single mode discards unsaved edits with no prompt, and World is 1.8 GB.
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class OpenFittingScene
{
    private const string JobName = "open-fitting-scene";
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        if (SceneManager.GetActiveScene().name == SceneName)
            return EditorJobResult.Success("already open: " + ScenePath);

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (open.isLoaded && open.isDirty)
                return EditorJobResult.Failure("scene '" + open.name + "' is dirty; refusing to open " +
                                               SceneName + " in Single mode over unsaved edits.");
        }

        if (!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
                ScenePath.Replace('/', Path.DirectorySeparatorChar))))
            return EditorJobResult.Failure("missing " + ScenePath);

        var opened = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!opened.IsValid() || opened.name != SceneName)
            return EditorJobResult.Failure("OpenScene did not produce '" + SceneName + "'");

        return EditorJobResult.Success("opened " + ScenePath);
    }
}
