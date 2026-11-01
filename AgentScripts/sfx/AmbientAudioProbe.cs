// Play-mode only: lists every playing AudioSource in the loaded scenes, including DontDestroyOnLoad
// objects, and calls an AMBIENT source a failure. Reads only: it stops nothing, touches no save or scene,
// and returns one PASS/FAIL line followed by one line per playing source. ASCII only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.Core;

public static class AmbientAudioProbe
{
    // Mixer group authored by SfxContentBuilder.
    private const string AmbientGroupName = "Ambient";

    // Real clip prefixes in Assets/Editor/Audio/sfx-manifest.json. The weather cues use RAIN_/WIND_/THUNDER_
    // rather than one WEATHER_ prefix. INSECT_ is the Amb.Night bed (the Ambient group also catches it).
    private static readonly string[] AmbientClipPrefixes =
        { "AMBIENCE_", "ANIMAL_", "INSECT_", "RAIN_", "WIND_", "THUNDER_" };

    /// <summary>Pure judge: any audible ambient source fails the row.</summary>
    public static bool Judge(int ambient)
    {
        return ambient <= 0;
    }

    /// <summary>Pure self-check, run before every report so the judge cannot drift unnoticed.</summary>
    public static bool SelfCheck()
    {
        return Judge(0) && !Judge(1) && !Judge(4);
    }

    /// <summary>Report one row. Refuses outside play mode; never changes game state.</summary>
    public static string Report(string row)
    {
        if (!Application.isPlaying) return "REFUSED row=" + row + " reason=not-play-mode";
        if (!SelfCheck()) return "FAIL row=" + row + " reason=self-check";

        var lines = new List<string>();
        var ambient = 0;
        var suspect = 0;
        var playing = 0;
        foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
        {
            if (!IsLoadedSceneSource(source) || !source.isPlaying) continue;
            playing++;
            var kind = Classify(source);
            if (kind == "AMBIENT") ambient++;
            else if (kind == "SUSPECT") suspect++;
            lines.Add(Describe(kind, source));
        }

        var state = GameManager.HasInstance ? GameManager.Instance.CurrentState.ToString() : "None";
        var head = (Judge(ambient) ? "PASS" : "FAIL") + " row=" + row + " ambient=" + ambient +
                   " suspect=" + suspect + " playing=" + playing + " state=" + state;
        if (lines.Count == 0) return head;
        return head + "\n" + string.Join("\n", lines);
    }

    private static bool IsLoadedSceneSource(AudioSource source)
    {
        if (source == null || source.gameObject == null) return false;
        return source.gameObject.scene.IsValid();
    }

    private static string Classify(AudioSource source)
    {
        if (!IsAmbient(source)) return source.loop && source.volume > 0f ? "SUSPECT" : "OTHER";
        return source.volume <= 0f || source.mute ? "AMBIENT-SILENT" : "AMBIENT";
    }

    private static bool IsAmbient(AudioSource source)
    {
        var group = source.outputAudioMixerGroup;
        if (group != null && string.Equals(group.name, AmbientGroupName, StringComparison.OrdinalIgnoreCase))
            return true;
        var clip = source.clip;
        if (clip != null)
        {
            foreach (var prefix in AmbientClipPrefixes)
                if (clip.name.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }

        return PathOf(source.transform).IndexOf("Enviro", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string Describe(string kind, AudioSource source)
    {
        var clip = source.clip;
        var group = source.outputAudioMixerGroup;
        return kind +
               " path=" + PathOf(source.transform) +
               " clip=" + (clip != null ? clip.name : "<none>") +
               " loop=" + source.loop +
               " volume=" + source.volume.ToString("0.00", CultureInfo.InvariantCulture) +
               " mute=" + source.mute +
               " blend=" + source.spatialBlend.ToString("0.00", CultureInfo.InvariantCulture) +
               " mixer=" + (group != null ? group.name : "<none>");
    }

    private static string PathOf(Transform transform)
    {
        var path = new StringBuilder(transform.name);
        for (var parent = transform.parent; parent != null; parent = parent.parent)
            path.Insert(0, parent.name + "/");
        return path.ToString();
    }
}
