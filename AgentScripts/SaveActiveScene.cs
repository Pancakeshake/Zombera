using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Saves the ACTIVE scene, but only after checking which scene that is.
/// </summary>
/// <remarks>
///     This repo has a documented hazard around saving scenes: several are regenerated work, and one
///     (<c>World_Gen.unity</c>) is ~1.7 GB, so a stray save there is expensive and pointless. The guard is the
///     whole point of the script - it refuses anything that is not the expected path rather than saving
///     "whatever happens to be open".
/// </remarks>
public static class SaveActiveScene
{
    private static string _expectedPath = "Assets/00_Scenes/03_Tooling Scenes/ZombieTest.unity";

    public static string Run()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var before = scene.isDirty;

        if (scene.path != _expectedPath)
            return $"[REFUSED] active scene is '{scene.path}', not '{_expectedPath}'. Nothing saved.";

        if (!before)
            return $"scene '{scene.name}' was not dirty; nothing to save.";

        var ok = EditorSceneManager.SaveScene(scene);
        var after = EditorSceneManager.GetActiveScene().isDirty;
        return $"SaveScene('{scene.path}') ok={ok} dirtyBefore={before} dirtyAfter={after}";
    }
}
