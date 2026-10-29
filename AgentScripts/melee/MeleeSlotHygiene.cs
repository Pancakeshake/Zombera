#if UNITY_EDITOR
// MeleeSlotHygiene.cs — queue-owner hygiene around the melee play probe. Edit mode only; never saves.
//   HiddenRoots   : count + destroy leaked hidden ~PopulationService / ~SquadAutoEngageSweep roots (before arming).
//   ClearProfiler : ProfilerDriver.ClearAllFrames (after the play run).
//   ReaddWorld    : list World additively WITHOUT loading it (the queue owner's baseline layout).
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MeleeSlotHygiene
{
    private static readonly string[] HiddenRootNames = { "~PopulationService", "~SquadAutoEngageSweep" };
    private const string WorldScenePath = "Assets/00_Scenes/00_Game/World.unity";

    public static string HiddenRoots()
    {
        if (EditorApplication.isPlaying) return "REFUSED: playing";

        var counts = new int[HiddenRootNames.Length];
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go == null || go.transform.parent != null || EditorUtility.IsPersistent(go)) continue;
            var index = System.Array.IndexOf(HiddenRootNames, go.name);
            if (index < 0) continue;
            counts[index]++;
            Object.DestroyImmediate(go);
        }

        return HiddenRootNames[0] + "=" + counts[0] + " " + HiddenRootNames[1] + "=" + counts[1] + " (destroyed)";
    }

    public static string ClearProfiler()
    {
        UnityEditorInternal.ProfilerDriver.ClearAllFrames();
        return "profiler frames cleared";
    }

    public static string ReaddWorld()
    {
        if (EditorApplication.isPlaying) return "REFUSED: playing";

        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var open = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (open.path == WorldScenePath) return "World already listed loaded=" + open.isLoaded;
        }

        var scene = EditorSceneManager.OpenScene(WorldScenePath, OpenSceneMode.AdditiveWithoutLoading);
        return "World added loaded=" + scene.isLoaded + " dirty=" + scene.isDirty
            + " sceneCount=" + UnityEngine.SceneManagement.SceneManager.sceneCount;
    }
}
#endif
