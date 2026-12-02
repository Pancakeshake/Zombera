// GodotAdaptiveMusicCrossfader.cs — Milestone G39 (Lane A15): Smooth 4-layer volume-dB adaptive
// music crossfade state machine (Calm -> Tension -> Combat -> Horde) driven by live zombie alerts,
// suspicion, proximity & outbreak heat, with headless-safe procedural AudioStreamPlayer beds.

using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed class GodotAdaptiveMusicCrossfader
{
    public const float SilentDb = -48f;
    private const int SampleRateHz = 11025;
    private const float DeescalateHoldSec = 1.8f;

    // Calm/Tension beds dropped ~-13 dB (the idle "background noise"); Combat/Horde stay louder —
    // they only rise during active combat/horde and the stealth suite pins HordeDb > -14 dB.
    private static readonly float[] LayerMaxDb = { -30f, -26f, -17f, -13f };

    private readonly float[] _weights = { 1f, 0f, 0f, 0f };
    private readonly float[] _gainsDb = { -16f, SilentDb, SilentDb, SilentDb };
    private readonly AudioStreamPlayer[] _players = new AudioStreamPlayer[4];

    private Node _root;
    private bool _isHeadless = true;
    private float _holdTimerSec;
    private bool _hardMuted;

    public MusicState CurrentState { get; private set; } = MusicState.Calm;
    public (float Calm, float Tension, float Combat, float Horde) Weights =>
        (_weights[0], _weights[1], _weights[2], _weights[3]);
    public (float CalmDb, float TensionDb, float CombatDb, float HordeDb) GainsDb =>
        (_gainsDb[0], _gainsDb[1], _gainsDb[2], _gainsDb[3]);
    public float ActiveLayerDb => _gainsDb[(int)CurrentState];

    public void Initialize(Node parent)
    {
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        if (parent == null || _root != null) return;

        _root = new Node { Name = "G39AdaptiveMusicCrossfader" };
        parent.AddChild(_root);

        var bus = AudioServer.GetBusIndex("Ambience") >= 0 ? "Ambience" : "Master";
        string[] names = { "Calm", "Tension", "Combat", "Horde" };
        float[] freqs = { 73.4f, 92.5f, 110.0f, 65.4f };
        float[] pulses = { 0.45f, 1.35f, 2.60f, 3.80f };

        for (var i = 0; i < 4; i++)
        {
            var p = new AudioStreamPlayer
            {
                Name = $"AdaptiveMusic_{names[i]}",
                Bus = bus,
                VolumeDb = _isHeadless ? SilentDb : _gainsDb[i],
                Stream = BuildLoopingStem(freqs[i], pulses[i], 301 + i * 37)
            };
            _root.AddChild(p);
            _players[i] = p;
        }
    }

    public void Dispose()
    {
        for (var i = 0; i < 4; i++)
        {
            if (_players[i] != null && GodotObject.IsInstanceValid(_players[i]))
            {
                if (_players[i].Playing) _players[i].Stop();
                _players[i].Stream = null;
            }
            _players[i] = null;
        }
        if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
        _root = null;
    }

    public void Step(MusicState desired, float dt, bool allowPlayback = true, bool immediateHoldBypass = false)
    {
        if (_hardMuted) return;
        var clampedDt = MathF.Max(0f, dt);
        if (desired > CurrentState || immediateHoldBypass)
        {
            CurrentState = desired;
            _holdTimerSec = DeescalateHoldSec;
        }
        else if (desired < CurrentState)
        {
            _holdTimerSec -= clampedDt;
            if (_holdTimerSec <= 0f)
            {
                CurrentState = desired;
                _holdTimerSec = DeescalateHoldSec * 0.5f;
            }
        }

        // Faster escalation (~0.55s) vs smooth de-escalation (~1.1s)
        var rate = desired >= CurrentState ? 2.8f : 1.55f;
        var k = Math.Clamp(clampedDt * rate, 0f, 1f);
        var activeIdx = (int)CurrentState;

        for (var i = 0; i < 4; i++)
        {
            var targetW = i == activeIdx ? 1f : 0f;
            _weights[i] = Mathf.Lerp(_weights[i], targetW, k);
            _gainsDb[i] = WeightToDb(_weights[i], LayerMaxDb[i]);
            SyncPlayer(i, allowPlayback);
        }
    }

    public void StopAllGameplayAudio()
    {
        _hardMuted = true;
        for (var i = 0; i < 4; i++)
        {
            var p = _players[i];
            if (p == null || !GodotObject.IsInstanceValid(p)) continue;
            p.VolumeDb = SilentDb;
            if (p.Playing) p.Stop();
            _weights[i] = i == 0 ? 1f : 0f;
            _gainsDb[i] = SilentDb;
        }
        CurrentState = MusicState.Calm;
    }

    public void ResumeGameplayAudio() => _hardMuted = false;

    public void ResetToCalm()
    {
        CurrentState = MusicState.Calm;
        _holdTimerSec = 0f;
        for (var i = 0; i < 4; i++)
        {
            _weights[i] = i == 0 ? 1f : 0f;
            _gainsDb[i] = WeightToDb(_weights[i], LayerMaxDb[i]);
            SyncPlayer(i, allowPlayback: false);
        }
    }

    public static float WeightToDb(float weight01, float maxDb)
    {
        if (weight01 <= 0.002f) return SilentDb;
        var db = maxDb + (20f * MathF.Log10(Math.Clamp(weight01, 0.002f, 1f)));
        return Math.Clamp(db, SilentDb, maxDb);
    }

    private void SyncPlayer(int idx, bool allowPlayback)
    {
        var p = _players[idx];
        if (p == null || !GodotObject.IsInstanceValid(p)) return;
        if (_isHeadless || !allowPlayback || _gainsDb[idx] <= SilentDb + 0.5f)
        {
            p.VolumeDb = SilentDb;
            if (p.Playing) p.Stop();
            return;
        }
        p.VolumeDb = _gainsDb[idx];
        if (!p.Playing) p.Play();
    }

    private static AudioStreamWav BuildLoopingStem(float baseHz, float pulseHz, int seed)
    {
        const float durationSec = 2.0f;
        var samples = (int)(SampleRateHz * durationSec);
        var pcm = new byte[samples * 2];
        var rng = new Random(seed);
        for (var i = 0; i < samples; i++)
        {
            var t = i / (float)SampleRateHz;
            var lfo = 0.55f + 0.45f * MathF.Sin(Mathf.Tau * pulseHz * t);
            var drone = MathF.Sin(Mathf.Tau * baseHz * t) * 0.65f
                + MathF.Sin(Mathf.Tau * (baseHz * 1.5f) * t) * 0.25f;
            var grit = ((float)rng.NextDouble() * 2f - 1f) * 0.02f;
            var val = Math.Clamp((drone * lfo + grit) * 0.24f, -0.95f, 0.95f);
            var s16 = (short)(val * 32767f);
            pcm[i * 2] = (byte)(s16 & 0xFF);
            pcm[i * 2 + 1] = (byte)((s16 >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRateHz,
            Stereo = false,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopBegin = 0,
            LoopEnd = samples,
            Data = pcm
        };
    }
}
