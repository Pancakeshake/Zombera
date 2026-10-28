// PLAY-MODE-ONLY verification glue: Boot carries its own unpacked [GameManager] (not the prefab), so the wired
// prefab's Audio rig never reaches the game. This clones the prefab's Audio child under the live [GameManager]
// and points every _listener field at the live AudioSystem. Nothing is saved; it vanishes when play mode exits.
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Audio;

public static class SfxRuntimeAttach
{
    private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/GameManager/[GameManager].prefab";

    public static string Run()
    {
        if (!Application.isPlaying) return "refused: not in play mode";
        var manager = GameObject.Find("[GameManager]");
        if (manager == null) return "refused: no live [GameManager]";
        if (manager.transform.Find("Audio") != null) return "already attached";

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var source = prefab != null ? prefab.transform.Find("Audio") : null;
        if (source == null) return "refused: prefab has no Audio child";

        var rig = Object.Instantiate(source.gameObject, manager.transform);
        rig.name = "Audio";
        var audioSystem = manager.transform.Find("AudioSystem");
        if (audioSystem != null && audioSystem.GetComponent<AudioListenerFollow>() == null)
            audioSystem.gameObject.AddComponent<AudioListenerFollow>();

        var retargeted = 0;
        foreach (var behaviour in rig.GetComponents<MonoBehaviour>())
        {
            var field = behaviour.GetType().GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || audioSystem == null) continue;
            field.SetValue(behaviour, audioSystem);
            retargeted++;
        }

        return "attached: components=" + rig.GetComponents<MonoBehaviour>().Length + " listenerRetargeted=" + retargeted +
               " service=" + (SfxService.Instance != null) + " voices=" + rig.GetComponentsInChildren<AudioSource>().Length;
    }
}
