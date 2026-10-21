// ReactivateSceneRoots.cs
// Restores the active scene after a render job died on its exception path BEFORE running its own restore, which left
// the UMA generator switched off and every later pipeline run reporting "UMA generators must be active scene objects".
using UMA;
using UnityEngine;
using Zombera.Editor;

public static class ReactivateSceneRoots
{
    public static string Run()
    {
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        var activated = 0;

        for (var i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null || roots[i].activeSelf) continue;
            roots[i].SetActive(true);
            activated++;
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include);
        return "activated " + activated + " root object(s); generator active=" +
               (generator != null && generator.gameObject.activeInHierarchy);
    }
}
