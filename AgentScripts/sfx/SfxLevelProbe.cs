// SfxLevelProbe.cs - in-play level probe for `unity command run_script`; one entry per call.
// Sample plays one generated 440 Hz tone straight into the SFX mixer group and records peak / 100 ms RMS peak
// over the steady part of the clip, then stores the row in SessionState because statics and locals do not cross
// run_script calls. It works at Time.timeScale 0 and with the Editor audio muted: the mute is cleared only for
// the sample and restored on every exit path. Check reads that row; Ratio is a pure judge over arguments passed
// in from separate play sessions. IndoorRow plays one fixed positional cue and reports the volume the service
// set plus the listener/source house ids, so it reads the rule, not the ear.
// Never touches saves, settings or scenes. ASCII only.
using System;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Core.Environment;
using Zombera.Interiors;

public static class SfxLevelProbe
{
    private const string Prefix = "SfxLevelProbe.";
    private const string IndoorCuePath = "Assets/02_Shared/Audio/Cues/Gun.PistolFire.asset";
    private const string IndoorTag = "probe.indoor";
    private const string ToneName = "~SfxLevelTone";
    private const float ToneSeconds = 1.2f;
    private const int ToneSampleRate = 44100;
    private const float ToneFrequency = 440f;
    private const float ToneAmplitude = 0.25f;
    private const float SampleStartSeconds = 0.1f;
    private const float SampleEndSeconds = ToneSeconds - 0.2f;
    private const float WindowSeconds = 0.1f;
    private const int BufferSize = 256;
    private const float SourceOffsetMeters = 20f;

    /// <summary>
    ///     Starts one generated 440 Hz tone through the SFX mixer group and returns immediately; poll with Check.
    ///     It does not use a cue or SfxService.Play2D, so the cue gate and its Time.timeScale 0 refusal cannot
    ///     block the sample. The Editor master mute is cleared only while this sampler runs.
    /// </summary>
    public static string Sample(string row)
    {
        if (!EditorApplication.isPlaying) return "FAIL row=" + row + " reason=not in play mode";
        if (SessionState.GetBool(Prefix + "active", false)) return "WAIT row=" + row + " reason=sample running";

        var service = SfxService.Instance;
        if (service == null) return "FAIL row=" + row + " reason=SfxService.Instance missing";

        var group = ReadSfxGroup(service);
        if (group == null) return "FAIL row=" + row + " reason=_sfxGroup is null";

        var otherAtStart = CountOtherPlaying(null);
        if (otherAtStart > 0) return "VOID row=" + row + " reason=other-audio";

        AudioClip clip = null;
        GameObject toneObject = null;
        AudioSource toneSource = null;
        EditorApplication.CallbackFunction tick = null;
        var left = new float[BufferSize];
        var right = new float[BufferSize];
        var mutePrior = EditorUtility.audioMasterMute;
        var muteApplied = false;
        var toneCreated = false;
        var finished = false;
        var otherSeen = 0;
        var peak = 0f;
        var rmsPeak = 0f;
        var sumSquares = 0.0;
        var sampleCount = 0;
        var sampling = false;
        var started = 0.0;
        var windowStarted = 0.0;

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode) Finish(SampleEnd.PlayModeEnded, "play mode ended");
        }

        void Finish(SampleEnd end, string error)
        {
            if (finished) return;
            finished = true;
            if (tick != null) EditorApplication.update -= tick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            if (ShouldRestoreMute(end, muteApplied)) EditorUtility.audioMasterMute = mutePrior;
            if (toneSource != null) toneSource.Stop();
            if (toneCreated && toneObject != null) UnityEngine.Object.Destroy(toneObject);
            if (toneCreated && clip != null) UnityEngine.Object.Destroy(clip);

            SessionState.SetInt(Prefix + "muteRestored", EditorUtility.audioMasterMute ? 1 : 0);
            SessionState.SetInt(Prefix + "other", otherSeen);
            if (end == SampleEnd.Complete)
            {
                SessionState.SetFloat(Prefix + "peak", peak);
                SessionState.SetFloat(Prefix + "rms100", rmsPeak);
                SessionState.SetFloat(Prefix + "listenerVolume", AudioListener.volume);
            }
            else
            {
                SessionState.SetString(Prefix + "error", error);
            }

            SessionState.SetBool(Prefix + "active", false);
            SessionState.SetBool(Prefix + "done", true);
        }

        SessionState.SetString(Prefix + "row", row);
        SessionState.SetString(Prefix + "error", string.Empty);
        SessionState.SetInt(Prefix + "mutePrior", mutePrior ? 1 : 0);
        SessionState.SetInt(Prefix + "muteRestored", -1);
        SessionState.SetInt(Prefix + "other", 0);
        SessionState.SetBool(Prefix + "done", false);
        SessionState.SetBool(Prefix + "active", true);

        try
        {
            clip = CreateToneClip();
            if (clip == null) throw new InvalidOperationException("tone clip was null");
            toneObject = new GameObject(ToneName);
            toneCreated = true;
            toneSource = toneObject.AddComponent<AudioSource>();
            toneSource.clip = clip;
            toneSource.loop = false;
            toneSource.playOnAwake = false;
            toneSource.spatialBlend = 0f;
            toneSource.volume = 1f;
            toneSource.pitch = 1f;
            toneSource.outputAudioMixerGroup = group;

            EditorUtility.audioMasterMute = false;
            muteApplied = true;
            toneSource.Play();
            started = EditorApplication.timeSinceStartup;
            windowStarted = started;
        }
        catch (Exception ex)
        {
            Finish(SampleEnd.Error, "setup " + ex.GetType().Name);
            return "FAIL row=" + row + " reason=setup " + ex.GetType().Name;
        }

        tick = () =>
        {
            if (finished) return;
            try
            {
                if (!EditorApplication.isPlaying)
                {
                    Finish(SampleEnd.PlayModeEnded, "play mode ended");
                    return;
                }

                var now = EditorApplication.timeSinceStartup;
                var elapsed = now - started;
                var others = CountOtherPlaying(toneSource);
                if (others > otherSeen) otherSeen = others;

                if (elapsed < SampleStartSeconds) return;
                if (!sampling)
                {
                    sampling = true;
                    windowStarted = now;
                }

                AudioListener.GetOutputData(left, 0);
                AudioListener.GetOutputData(right, 1);
                for (var i = 0; i < left.Length; i++)
                {
                    var a = left[i];
                    var b = right[i];
                    peak = Mathf.Max(peak, Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)));
                    sumSquares += (double)a * a + (double)b * b;
                    sampleCount += 2;
                }

                if (now - windowStarted >= WindowSeconds)
                {
                    rmsPeak = Mathf.Max(rmsPeak, WindowRms(sumSquares, sampleCount));
                    sumSquares = 0.0;
                    sampleCount = 0;
                    windowStarted = now;
                }

                if (elapsed < SampleEndSeconds) return;
                rmsPeak = Mathf.Max(rmsPeak, WindowRms(sumSquares, sampleCount));
                Finish(SampleEnd.Complete, string.Empty);
            }
            catch (Exception ex)
            {
                Finish(SampleEnd.Error, "tick " + ex.GetType().Name);
            }
        };

        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.update += tick;
        return "STARTED row=" + row + " tone=" + F(ToneFrequency) + "Hz" +
               " steady=" + F(SampleStartSeconds) + ".." + F(SampleEndSeconds) + "s" +
               " mutePrior=" + (mutePrior ? 1 : 0) +
               " listenerVolume=" + F(AudioListener.volume);
    }

    /// <summary>Returns the stored row, or WAIT while the sampler is still running.</summary>
    public static string Check(string row)
    {
        if (SessionState.GetBool(Prefix + "active", false)) return "WAIT row=" + row;

        var storedRow = SessionState.GetString(Prefix + "row", string.Empty);
        if (!SessionState.GetBool(Prefix + "done", false)) return "WAIT row=" + row + " reason=no sample";
        if (!string.Equals(storedRow, row, StringComparison.Ordinal))
            return "WAIT row=" + row + " reason=stored row is " + storedRow;

        var error = SessionState.GetString(Prefix + "error", string.Empty);
        SessionState.SetBool(Prefix + "done", false);
        var other = SessionState.GetInt(Prefix + "other", 0);
        var tail = " mutePrior=" + SessionState.GetInt(Prefix + "mutePrior", -1) +
                   " muteRestored=" + SessionState.GetInt(Prefix + "muteRestored", -1) +
                   " other=" + other;
        if (!string.IsNullOrEmpty(error)) return "FAIL row=" + row + " reason=" + error + tail;

        var metrics = "peak=" + F(SessionState.GetFloat(Prefix + "peak", 0f)) +
                      " rms100=" + F(SessionState.GetFloat(Prefix + "rms100", 0f)) +
                      " listenerVolume=" + F(SessionState.GetFloat(Prefix + "listenerVolume", 0f));
        if (other > 0) return "VOID row=" + row + " reason=other-audio " + metrics + tail;
        return "row=" + row + " " + metrics + tail;
    }

    /// <summary>Pure judge: PASS only when the listener-volume-normalised peak ratio is 0.45..0.55.</summary>
    public static string Ratio(string before, string after)
    {
        var selfCheck = SelfCheck();
        if (selfCheck != null) return selfCheck;
        return Judge(before, after);
    }

    /// <summary>
    ///     Plays one fixed positional cue 20 m east of the player and reports the service's voice volume plus the
    ///     listener and source house ids. Indoors with that point outside, voiceVolume should be cueVolume x gain.
    /// </summary>
    public static string IndoorRow(string row)
    {
        if (!EditorApplication.isPlaying) return "FAIL row=" + row + " reason=not in play mode";

        var service = SfxService.Instance;
        if (service == null) return "FAIL row=" + row + " reason=SfxService.Instance missing";
        var cue = LoadCue(IndoorCuePath);
        if (cue == null) return "FAIL row=" + row + " reason=Gun.PistolFire cue missing";
        var player = FindPlayer();
        if (player == null) return "FAIL row=" + row + " reason=no Player UnitController";

        var point = player.transform.position + Vector3.right * SourceOffsetMeters;
        if (!service.Play(cue, point, IndoorTag)) return "FAIL row=" + row + " reason=Play refused";

        var sourceHouse = HouseRegistry.TryGetHouseAt(point, out var house) ? house.Id : 0;
        var listenerHouse = GameEnvironment.InteriorFocusInside ? GameEnvironment.InteriorFocusHouseId : 0;
        return "row=" + row +
               " played=1 voiceVolume=" + F(VoiceVolume(service, cue)) +
               " cueVolume=" + F(cue.Volume) +
               " listenerHouse=" + listenerHouse +
               " sourceHouse=" + sourceHouse +
               " inside=" + (GameEnvironment.InteriorFocusInside ? 1 : 0) +
               " outsideGain=" + F(ReadOutsideGain(service)) +
               " source=" + V(point) +
               " player=" + V(player.transform.position);
    }

    /// <summary>
    ///     Moves the player to a random occupied ground-floor cell of the nearest registered house, without input
    ///     and without touching a scene asset or save. The interior view still has to tick (0.2 s) to publish the
    ///     focus, so wait a moment before IndoorRow.
    /// </summary>
    public static string EnterHouse(string row)
    {
        if (!EditorApplication.isPlaying) return "FAIL row=" + row + " reason=not in play mode";

        var player = FindPlayer();
        if (player == null) return "FAIL row=" + row + " reason=no Player UnitController";

        var houses = new HouseHandle[8];
        var count = HouseRegistry.FindHousesNear(player.transform.position, 250f, houses);
        if (count == 0) return "FAIL row=" + row + " reason=no registered house within 250 m";

        var house = houses[0];
        uint rng = 0x9E3779B9u;
        var point = house.RandomInteriorPoint(0, ref rng);
        player.transform.position = point;
        return "row=" + row + " teleported=1 house=" + house.Id + " storeys=" + house.StoreyCount +
               " point=" + V(point);
    }

    private static string Judge(string before, string after)
    {
        if (!TryReadToken(before, "peak=", out var beforePeak) ||
            !TryReadToken(before, "listenerVolume=", out var beforeVolume) ||
            !TryReadToken(after, "peak=", out var afterPeak) ||
            !TryReadToken(after, "listenerVolume=", out var afterVolume))
        {
            return "FAIL reason=row has no peak/listenerVolume";
        }

        if (beforeVolume <= 0f || beforePeak <= 0f) return "FAIL reason=before row is silent";
        var beforeNormalised = beforePeak / beforeVolume;
        var afterNormalised = afterPeak / afterVolume;
        var ratio = afterNormalised / beforeNormalised;
        var pass = ratio >= 0.45f && ratio <= 0.55f;
        return (pass ? "PASS" : "FAIL") +
               " ratio=" + F(ratio) +
               " beforeNormalised=" + F(beforeNormalised) +
               " afterNormalised=" + F(afterNormalised);
    }

    private static string SelfCheck()
    {
        const string before = "row=x peak=0.4000 rms100=0.2000 listenerVolume=1.0000";
        const string half = "row=y peak=0.2000 rms100=0.1000 listenerVolume=1.0000";
        const string low = "row=y peak=0.1600 rms100=0.0800 listenerVolume=1.0000";

        if (!Judge(before, half).StartsWith("PASS", StringComparison.Ordinal))
            return "SELF-CHECK FAIL reason=0.50 did not PASS";
        if (!Judge(before, low).StartsWith("FAIL", StringComparison.Ordinal))
            return "SELF-CHECK FAIL reason=0.40 did not FAIL";

        // Pure checks only: the teardown plan is shared with the live sampler, but the actual
        // EditorUtility.audioMasterMute write and Object.Destroy calls need a live Editor audio device and
        // play mode, so the restore call itself cannot be exercised purely here.
        if (!ShouldRestoreMute(SampleEnd.Error, true))
            return "SELF-CHECK FAIL reason=error path would not restore mute";
        if (!ShouldRestoreMute(SampleEnd.PlayModeEnded, true))
            return "SELF-CHECK FAIL reason=play-mode-ended path would not restore mute";
        if (!ShouldRestoreMute(SampleEnd.Complete, true))
            return "SELF-CHECK FAIL reason=complete path would not restore mute";
        if (ShouldRestoreMute(SampleEnd.Running, true))
            return "SELF-CHECK FAIL reason=running path would restore mute early";
        if (ShouldRestoreMute(SampleEnd.Error, false))
            return "SELF-CHECK FAIL reason=unmuted error path would restore mute";
        return null;
    }

    private enum SampleEnd
    {
        Running,
        Complete,
        PlayModeEnded,
        Error
    }

    private static bool ShouldRestoreMute(SampleEnd end, bool muteApplied)
    {
        return muteApplied && end != SampleEnd.Running;
    }

    private static AudioMixerGroup ReadSfxGroup(SfxService service)
    {
        var field = typeof(SfxService).GetField("_sfxGroup", BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null ? field.GetValue(service) as AudioMixerGroup : null;
    }

    private static int CountOtherPlaying(AudioSource own)
    {
        var sources = UnityEngine.Object.FindObjectsByType<AudioSource>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var count = 0;
        for (var i = 0; i < sources.Length; i++)
        {
            var candidate = sources[i];
            if (candidate == null || candidate == own) continue;
            if (candidate.isPlaying) count++;
        }

        return count;
    }

    private static AudioClip CreateToneClip()
    {
        var samples = Mathf.RoundToInt(ToneSeconds * ToneSampleRate);
        var clip = AudioClip.Create(ToneName, samples, 1, ToneSampleRate, false);
        if (clip == null) return null;

        var data = new float[samples];
        var step = 2f * Mathf.PI * ToneFrequency / ToneSampleRate;
        for (var i = 0; i < samples; i++) data[i] = ToneAmplitude * Mathf.Sin(step * i);
        clip.SetData(data, 0);
        return clip;
    }

    private static SfxCue LoadCue(string path)
    {
        return AssetDatabase.LoadAssetAtPath<SfxCue>(path);
    }

    private static UnitController FindPlayer()
    {
        var units = UnityEngine.Object.FindObjectsByType<UnitController>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (var i = 0; i < units.Length; i++)
            if (units[i] != null && units[i].Role == UnitRole.Player)
                return units[i];
        return null;
    }

    private static float VoiceVolume(SfxService service, SfxCue cue)
    {
        var field = typeof(SfxService).GetField("_sources", BindingFlags.Instance | BindingFlags.NonPublic);
        if (!(field != null && field.GetValue(service) is AudioSource[] sources)) return -1f;

        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            if (source == null || !source.isPlaying || source.spatialBlend <= 0f) continue;
            if (!IsCueClip(cue, source.clip)) continue;
            return source.volume;
        }

        return -1f;
    }

    private static bool IsCueClip(SfxCue cue, AudioClip clip)
    {
        for (var i = 0; i < cue.ClipCount; i++)
            if (cue.GetClip(i) == clip)
                return true;
        return false;
    }

    private static float ReadOutsideGain(SfxService service)
    {
        var field = typeof(SfxService).GetField("_indoorOutsideGain",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null ? (float)field.GetValue(service) : 0.5f;
    }

    private static float WindowRms(double sumSquares, int sampleCount)
    {
        return sampleCount > 0 ? (float)Math.Sqrt(sumSquares / sampleCount) : 0f;
    }

    private static bool TryReadToken(string row, string token, out float value)
    {
        value = 0f;
        if (string.IsNullOrEmpty(row)) return false;
        var at = row.IndexOf(token, StringComparison.Ordinal);
        if (at < 0) return false;

        var start = at + token.Length;
        var end = start;
        while (end < row.Length && IsNumberChar(row[end])) end++;
        if (end == start) return false;
        return float.TryParse(row.Substring(start, end - start), NumberStyles.Float,
            CultureInfo.InvariantCulture, out value);
    }

    private static bool IsNumberChar(char c)
    {
        return char.IsDigit(c) || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E';
    }

    private static string F(float value)
    {
        return value.ToString("0.#####", CultureInfo.InvariantCulture);
    }

    private static string V(Vector3 value)
    {
        return "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";
    }
}
