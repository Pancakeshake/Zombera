// One-time Boot.unity wiring (user-approved via GrandPlan, "Save Boot once"). Boot carries its own unpacked
// [GameManager], so the prefab wiring never reaches the game. Entries (run_script, each returns one line):
//   WireBootAudio.Preflight()  - Boot is the only open scene and not dirty
//   WireBootAudio.Wire()       - reuse SfxPrefabWiring.WireContents on Boot's GameManager root, remove the
//                                UMAPreviewCamera AudioListener, save Boot.unity ONLY
//   WireBootAudio.Listeners()  - play mode: count ENABLED AudioListeners and name them; SfxService present?
// GameManager.EnsureSingleAudioListener picks by activeInHierarchy and re-enables its pick, so a merely disabled
// listener on UMAPreviewCamera (a RenderTexture preview camera) can still win; the component is removed instead.
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class WireBootAudio
{
    private const string BootPath = "Assets/00_Scenes/00_Game/Boot.unity";

    public static string Preflight()
    {
        var count = SceneManager.sceneCount;
        var scene = SceneManager.GetActiveScene();
        return "sceneCount=" + count + " active=" + scene.path + " dirty=" + scene.isDirty +
               " playing=" + EditorApplication.isPlaying + " ok=" +
               (count == 1 && scene.path == BootPath && !scene.isDirty && !EditorApplication.isPlaying);
    }

    public static string Wire()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || SceneManager.sceneCount != 1 || scene.path != BootPath)
            return "refused: " + Preflight();
        if (scene.isDirty) return "refused: Boot is dirty before wiring";

        var root = FindGameManagerRoot(scene);
        if (root == null) return "refused: no AudioSystem/AudioListener root found in Boot";

        var method = typeof(Zombera.Editor.Audio.SfxPrefabWiring).GetMethod("WireContents",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) return "refused: SfxPrefabWiring.WireContents not found";
        var report = new List<string>();
        var changed = (bool)method.Invoke(null, new object[] { root, report });

        var removed = RemovePreviewListener(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        var saved = EditorSceneManager.SaveScene(scene);
        return "root=" + root.name + " wiringChanged=" + changed + " previewListenerRemoved=" + removed +
               " saved=" + saved + " | " + string.Join("; ", report);
    }

    public static string Listeners()
    {
        var all = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var sb = new StringBuilder();
        var enabled = 0;
        foreach (var listener in all)
        {
            var on = listener.enabled && listener.gameObject.activeInHierarchy;
            if (on) enabled++;
            sb.Append(' ').Append(listener.gameObject.name).Append(on ? "(ON)" : "(off)");
        }

        return "playing=" + EditorApplication.isPlaying + " listenersTotal=" + all.Length + " enabled=" + enabled +
               " service=" + (Zombera.Audio.SfxService.Instance != null) + " :" + sb;
    }

    private static GameObject FindGameManagerRoot(Scene scene)
    {
        foreach (var top in scene.GetRootGameObjects())
        {
            var audioSystem = top.transform.Find("AudioSystem");
            if (audioSystem != null && audioSystem.GetComponent<AudioListener>() != null) return top;
        }

        return null;
    }

    private static bool RemovePreviewListener(Scene scene)
    {
        foreach (var top in scene.GetRootGameObjects())
        foreach (var listener in top.GetComponentsInChildren<AudioListener>(true))
        {
            if (listener.gameObject.name != "UMAPreviewCamera") continue;
            Object.DestroyImmediate(listener);
            return true;
        }

        return false;
    }
}
