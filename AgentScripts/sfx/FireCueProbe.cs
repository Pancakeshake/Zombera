// v3t fire-loop probe. Check() is read-only and works in edit or play mode: it loads the three cue
// assets, prints their authored values, proves each cue references the Vefects wav in place, and checks
// the sha256 of that wav AND its .meta against the pre-slot values passed in. LoopRow(size) and StopRow()
// need play mode and a joined world: LoopRow starts a loop on a temp object 5 m ahead of the player,
// reports the live voice and the recorded start volume, then retunes the loop with
// SetLoopParams(handle, 0.2, 1) and reports startVolumeAfterSet and voiceVolumeAfterSet (they must
// differ, because the retune must not rewrite the StartLoop record); StopRow stops it, destroys the temp
// object and reports the voice released.
// Statics reset between run_script calls, so the handle/voice/temp names live in SessionState. The probe
// never touches saves, settings or scenes. ASCII only.
using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Zombera.Audio;
using Zombera.Core;
using Zombera.Systems;

public static class FireCueProbe
{
    private const string CueRoot = "Assets/02_Shared/Audio/Cues";
    private const string MixerPath = "Assets/02_Shared/Audio/Mixers/Zombera.mixer";
    private const string VefectsRoot = "Assets/Vefects/Free Fire VFX URP/Audio";
    private const string TempPrefix = "~FireCueProbe.";
    private const string KeyPrefix = "FireCueProbe.";
    private const float AheadMeters = 5f;

    private static readonly string[] CueIds = { "Fire.Small", "Fire.Medium", "Fire.Big" };

    private static readonly string[] ClipFiles =
    {
        "SFX_FireSmall_L.wav", "SFX_FireMedium_L.wav", "SFX_FireBig_L.wav"
    };

    private static int _handle
    {
        get => SessionState.GetInt(KeyPrefix + "handle", 0);
        set => SessionState.SetInt(KeyPrefix + "handle", value);
    }

    // Unity 6.6 made GetInstanceID an error; an EntityId round-trips through SessionState as text.
    private static string _voiceId
    {
        get => SessionState.GetString(KeyPrefix + "voice", string.Empty);
        set => SessionState.SetString(KeyPrefix + "voice", value);
    }

    private static string _tempName
    {
        get => SessionState.GetString(KeyPrefix + "temp", string.Empty);
        set => SessionState.SetString(KeyPrefix + "temp", value);
    }

    private static string _cueId
    {
        get => SessionState.GetString(KeyPrefix + "cue", string.Empty);
        set => SessionState.SetString(KeyPrefix + "cue", value);
    }

    /// <summary>
    ///     Edit or play mode, read-only. Pass the three pre-slot Vefects sha256 pairs (wav then .meta),
    ///     small/medium/big. Prints one PASS/FAIL line per cue with the authored playback values, the
    ///     in-place path proof and both sha256 proofs.
    /// </summary>
    public static string Check(string smallWavSha256, string smallMetaSha256,
        string mediumWavSha256, string mediumMetaSha256, string bigWavSha256, string bigMetaSha256)
    {
        var wav = new[] { smallWavSha256, mediumWavSha256, bigWavSha256 };
        var meta = new[] { smallMetaSha256, mediumMetaSha256, bigMetaSha256 };
        var lines = new StringBuilder();
        for (var i = 0; i < CueIds.Length; i++)
        {
            if (i > 0) lines.Append('\n');
            lines.Append(CheckOne(CueIds[i], ClipFiles[i], wav[i], meta[i]));
        }

        return lines.ToString();
    }

    /// <summary>
    ///     Play mode, world joined. Starts the named cue (small/medium/big) on a temp object 5 m ahead of
    ///     the player and returns the handle plus the live voice's clip, loop, volume, isPlaying and group.
    /// </summary>
    public static string LoopRow(string size)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!GameplayActive()) return "not in a gameplay state";
        if (_handle != 0) return "already running handle=" + _handle + " (call StopRow first)";
        var cueId = CueFor(size);
        if (cueId == null) return "unknown size: " + size + " (small, medium or big)";
        var cue = LoadCue(cueId);
        if (cue == null) return "FAIL cue asset missing: " + CuePath(cueId);
        var player = FindPlayer();
        if (player == null) return "no player unit";
        if (SfxService.Instance == null) return "no SfxService";

        var tempName = TempPrefix + Guid.NewGuid().ToString("N").Substring(0, 8);
        var temp = new GameObject(tempName);
        temp.transform.position = player.position + player.forward * AheadMeters;
        var handle = SfxService.Instance.StartLoop(cue, temp.transform, "FireCueProbe");
        if (handle == 0)
        {
            UnityEngine.Object.Destroy(temp);
            return "FAIL StartLoop returned 0 cue=" + cueId + " position=" + V(temp.transform.position);
        }

        var voice = FindVoice(cue, temp.transform.position);
        if (voice == null)
        {
            SfxService.Instance.StopLoop(handle);
            UnityEngine.Object.Destroy(temp);
            return "FAIL no playing voice for handle=" + handle + " cue=" + cueId;
        }

        var startVolume = SfxService.Instance.GetLoopStartVolume(handle);
        var retuned = SfxService.Instance.SetLoopParams(handle, 0.2f, 1f);
        var startVolumeAfterSet = SfxService.Instance.GetLoopStartVolume(handle);
        var voiceVolumeAfterSet = voice.volume;

        _handle = handle;
        _voiceId = voice.GetEntityId().ToString();
        _tempName = tempName;
        _cueId = cueId;
        return "PASS cue=" + cueId + " handle=" + handle + " clip=" + ClipName(voice.clip) +
               " loop=" + voice.loop + " cueVolume=" + F(cue.Volume) + " voiceVolume=" + F(voice.volume) +
               " startVolume=" + F(startVolume) + " setLoopParams=" + retuned +
               " startVolumeAfterSet=" + F(startVolumeAfterSet) +
               " voiceVolumeAfterSet=" + F(voiceVolumeAfterSet) +
               " isPlaying=" + voice.isPlaying + " mixerGroup=" + MixerGroup(voice) +
               " spatialBlend=" + F(voice.spatialBlend) + " maxDistance=" + F(voice.maxDistance) +
               " temp=" + tempName + " position=" + V(temp.transform.position);
    }

    /// <summary>Play mode. Stops the loop started by LoopRow, destroys its temp object, reports release.</summary>
    public static string StopRow()
    {
        if (!Application.isPlaying) return "not in play mode";
        var handle = _handle;
        if (handle == 0) return "no active loop (call LoopRow first)";
        var cueId = _cueId;
        var voice = FindVoiceById(_voiceId);
        var clip = voice != null ? ClipName(voice.clip) : "none";
        var loop = voice != null && voice.loop;
        var volume = voice != null ? F(voice.volume) : "none";
        var group = voice != null ? MixerGroup(voice) : "none";

        SfxService.Instance.StopLoop(handle);
        var playing = voice != null && voice.isPlaying;
        var temp = string.IsNullOrEmpty(_tempName) ? null : GameObject.Find(_tempName);
        if (temp != null) UnityEngine.Object.Destroy(temp);

        _handle = 0;
        _voiceId = string.Empty;
        _tempName = string.Empty;
        _cueId = string.Empty;
        return "PASS cue=" + cueId + " handle=" + handle + " voiceReleased=" + (!playing) +
               " isPlaying=" + playing + " clip=" + clip + " loop=" + loop + " volume=" + volume +
               " mixerGroup=" + group + " tempDestroyed=" + (temp != null);
    }

    private static string CheckOne(string cueId, string clipFile, string expectedWavSha, string expectedMetaSha)
    {
        var assetPath = CuePath(cueId);
        var vefectsPath = VefectsRoot + "/" + clipFile;
        var metaPath = vefectsPath + ".meta";
        var vefectsSha = Sha256(vefectsPath);
        var metaSha = Sha256(metaPath);
        var shaMatches = Matches(expectedWavSha, vefectsSha);
        var metaMatches = Matches(expectedMetaSha, metaSha);
        var cue = LoadCue(cueId);
        if (cue == null)
        {
            return "FAIL cue=" + cueId + " asset=" + assetPath + " reason=missing-cue" +
                   " vefects=" + vefectsPath + " vefectsSha=" + vefectsSha + " shaMatches=" + shaMatches +
                   " meta=" + metaPath + " metaSha=" + metaSha + " metaMatches=" + metaMatches;
        }

        var clip = cue.GetClip(0);
        if (clip == null)
        {
            return "FAIL cue=" + cueId + " asset=" + assetPath + " reason=no-clip" +
                   " vefects=" + vefectsPath + " vefectsSha=" + vefectsSha + " shaMatches=" + shaMatches +
                   " meta=" + metaPath + " metaSha=" + metaSha + " metaMatches=" + metaMatches;
        }

        var clipPath = AssetDatabase.GetAssetPath(clip);
        var inPlace = string.Equals(clipPath, vefectsPath, StringComparison.Ordinal);
        var pass = cue.CueId == cueId && cue.Loop && cue.Bus == SfxBus.Sfx &&
                   Mathf.Approximately(cue.SpatialBlend, 1f) &&
                   Mathf.Approximately(cue.MinDistance, 2f) &&
                   Mathf.Approximately(cue.MaxDistance, 30f) && cue.MaxInstances == 4 &&
                   Mathf.Approximately(cue.MinIntervalSeconds, 0f) && cue.Priority == 96 &&
                   Mathf.Approximately(cue.Volume, 0.6f) && Mathf.Approximately(cue.VolumeJitter, 0f) &&
                   Mathf.Approximately(cue.PitchMin, 1f) && Mathf.Approximately(cue.PitchMax, 1f) &&
                   inPlace && shaMatches && metaMatches;
        return (pass ? "PASS" : "FAIL") + " cue=" + cueId + " clip=" + clip.name +
               " length=" + F(clip.length) + " channels=" + clip.channels + " loop=" + cue.Loop +
               " bus=" + cue.Bus + " mixerGroup=" + MixerGroupName(cue.Bus) +
               " spatialBlend=" + F(cue.SpatialBlend) + " minDistance=" + F(cue.MinDistance) +
               " maxDistance=" + F(cue.MaxDistance) + " maxInstances=" + cue.MaxInstances +
               " minInterval=" + F(cue.MinIntervalSeconds) + " priority=" + cue.Priority +
               " volume=" + F(cue.Volume) + " volumeJitter=" + F(cue.VolumeJitter) +
               " pitch=" + F(cue.PitchMin) + "-" + F(cue.PitchMax) +
               " clipPath=" + clipPath + " inPlace=" + inPlace +
               " vefects=" + vefectsPath + " vefectsSha=" + vefectsSha + " shaMatches=" + shaMatches +
               " meta=" + metaPath + " metaSha=" + metaSha + " metaMatches=" + metaMatches;
    }

    private static string CueFor(string size)
    {
        switch ((size ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "small":
            case "fire.small":
                return "Fire.Small";
            case "medium":
            case "fire.medium":
                return "Fire.Medium";
            case "big":
            case "fire.big":
                return "Fire.Big";
            default:
                return null;
        }
    }

    private static SfxCue LoadCue(string cueId)
    {
        return AssetDatabase.LoadAssetAtPath<SfxCue>(CuePath(cueId));
    }

    private static string CuePath(string cueId)
    {
        return CueRoot + "/" + cueId + ".asset";
    }

    private static AudioSource FindVoice(SfxCue cue, Vector3 position)
    {
        var service = SfxService.Instance;
        if (service == null) return null;
        var clip = cue.GetClip(0);
        AudioSource best = null;
        var bestDistance = float.MaxValue;
        foreach (var source in service.GetComponentsInChildren<AudioSource>(true))
        {
            if (!source.isPlaying || !source.loop || source.clip == null) continue;
            if (clip != null && source.clip.name != clip.name) continue;
            var distance = (source.transform.position - position).sqrMagnitude;
            if (distance >= bestDistance) continue;
            best = source;
            bestDistance = distance;
        }

        return best;
    }

    private static AudioSource FindVoiceById(string id)
    {
        var service = SfxService.Instance;
        if (service == null || string.IsNullOrEmpty(id)) return null;
        foreach (var source in service.GetComponentsInChildren<AudioSource>(true))
        {
            if (source.GetEntityId().ToString() == id) return source;
        }

        return null;
    }

    private static string MixerGroup(AudioSource source)
    {
        return source != null && source.outputAudioMixerGroup != null
            ? source.outputAudioMixerGroup.name
            : "none";
    }

    private static string MixerGroupName(SfxBus bus)
    {
        var groupName = bus == SfxBus.Ambient ? "Ambient" : bus == SfxBus.Ui ? "UI" : "SFX";
        var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        if (mixer == null) return groupName + "(no-mixer)";
        var groups = mixer.FindMatchingGroups(groupName);
        return groups.Length > 0 ? groups[0].name : groupName + "(missing)";
    }

    private static string ClipName(AudioClip clip)
    {
        return clip != null ? clip.name : "none";
    }

    private static bool Matches(string expected, string actual)
    {
        return !string.IsNullOrEmpty(expected) &&
               string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string Sha256(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "missing";
        using (var stream = File.OpenRead(path))
        using (var sha = SHA256.Create())
        {
            var hash = sha.ComputeHash(stream);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var value in hash) builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }
    }

    private static bool GameplayActive()
    {
        if (!GameManager.HasInstance) return false;
        var state = GameManager.Instance.CurrentState;
        return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
    }

    private static Transform FindPlayer()
    {
        var manager = UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }

    private static string V(Vector3 value)
    {
        return "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";
    }

    private static string F(float value)
    {
        return value.ToString("0.000", CultureInfo.InvariantCulture);
    }
}
