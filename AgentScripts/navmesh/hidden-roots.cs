#if UNITY_EDITOR
// hidden-roots.cs — before arming a Boot play export: counts and destroys leftover hidden runtime roots
// (~PopulationService, ~SquadAutoEngageSweep) that a previous play session leaked into the edit-mode scenes.
// Edit mode only; it touches no asset and never saves. Run with `unity command run_script --entry HiddenRoots.Run`.
using UnityEditor;
using UnityEngine;

public static class HiddenRoots
{
    private static readonly string[] Names = { "~PopulationService", "~SquadAutoEngageSweep" };

    public static string Run()
    {
        if (EditorApplication.isPlaying)
            return "REFUSED: playing";

        var counts = new int[Names.Length];
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go == null || go.transform.parent != null || EditorUtility.IsPersistent(go))
                continue;
            var index = System.Array.IndexOf(Names, go.name);
            if (index < 0)
                continue;
            counts[index]++;
            Object.DestroyImmediate(go);
        }

        return Names[0] + "=" + counts[0] + " " + Names[1] + "=" + counts[1] + " (destroyed)";
    }
}
#endif
