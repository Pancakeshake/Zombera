// GodotSoundscapeDirector.cs — Lane L18 Tension Music & Ambient Bed Director:
// Smooth pop-free equal-power crossfade across CalmDay, EerieNight, OutbreakAlert, and CombatTension
// with zero _Process allocations, hysteresis anti-flicker, real 10,275-clip ambience integration,
// and 100% zero-Play / zero-CPU-waste Dummy-driver compatibility.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum SoundscapeMood
    {
        CalmDay = 0,
        EerieNight = 1,
        OutbreakAlert = 2,
        CombatTension = 3
    }

    public sealed class GodotSoundscapeDirector
    {
        public const int MoodCount = 4;
        public const float SilentDb = -60f;
        private const int SampleRateHz = 11025;
        private const float DeescalateHoldSec = 2.2f;
        private const float ActiveThresholdDb = -57.5f;

        private static readonly string[] MoodNames = { "CalmDay", "EerieNight", "OutbreakAlert", "CombatTension" };
        private static readonly float[] LayerMaxDb = { -34.0f, -32.0f, -28.5f, -26.0f };
        private static readonly string[] RealClipBanks = { "Ambience.Day", "Ambience.Night", null, null };

        private readonly AudioStreamPlayer[] _players = new AudioStreamPlayer[MoodCount];
        private readonly AudioStream[] _streams = new AudioStream[MoodCount];
        private readonly float[] _weights = { 1f, 0f, 0f, 0f };
        private readonly float[] _gainsDb = { -20f, SilentDb, SilentDb, SilentDb };

        private Node _root;
        private bool _isDummyDriver;
        private float _holdTimerSec;
        private float _recentCombatSec;
        private bool _realClipsBound;
        private bool _hardMuted;

        public SoundscapeMood CurrentMood { get; private set; } = SoundscapeMood.CalmDay;
        public SoundscapeMood TargetMood { get; private set; } = SoundscapeMood.CalmDay;
        public string CurrentMoodName => MoodNames[(int)CurrentMood];
        public bool IsDummyDriver => _isDummyDriver;
        public int ActiveLayerCount { get; private set; }
        public int DummySuppressedPlays { get; private set; }

        public (float CalmDay, float EerieNight, float OutbreakAlert, float CombatTension) Weights =>
            (_weights[0], _weights[1], _weights[2], _weights[3]);

        public (float CalmDayDb, float EerieNightDb, float OutbreakAlertDb, float CombatTensionDb) GainsDb =>
            (_gainsDb[0], _gainsDb[1], _gainsDb[2], _gainsDb[3]);

        public float GetWeight(SoundscapeMood mood) => _weights[(int)mood];
        public float GetGainDb(SoundscapeMood mood) => _gainsDb[(int)mood];

        public void Initialize(Node parent, bool isDummyDriver)
        {
            if (parent == null || _root != null) return;
            _isDummyDriver = isDummyDriver;
            _root = new Node { Name = "GodotSoundscapeDirector" };
            parent.AddChild(_root);

            var bus = GodotAudioDriverGuard.ResolveSafeBus("Ambience");
            for (var i = 0; i < MoodCount; i++)
            {
                var p = new AudioStreamPlayer
                {
                    Name = $"SoundscapeBed_{MoodNames[i]}",
                    Bus = bus,
                    VolumeDb = SilentDb
                };
                if (!_isDummyDriver)
                {
                    _streams[i] = BuildFallbackBed((SoundscapeMood)i);
                    p.Stream = _streams[i];
                }
                _root.AddChild(p);
                _players[i] = p;
            }
            ResetToMood(SoundscapeMood.CalmDay);
        }

        public void BindRealAmbienceFromLibrary(GodotSoundLibraryRouter library)
        {
            if (_isDummyDriver || _realClipsBound || library == null) return;
            _realClipsBound = true;
            for (var i = 0; i < MoodCount; i++)
            {
                var bank = RealClipBanks[i];
                if (string.IsNullOrEmpty(bank)) continue;
                if (!library.TryPickLoopStream(bank, out var stream) || stream == null) continue;
                _streams[i] = stream;
                var p = _players[i];
                if (p != null && GodotObject.IsInstanceValid(p))
                {
                    var wasPlaying = p.Playing;
                    if (wasPlaying) p.Stop();
                    p.Stream = stream;
                    if (wasPlaying) p.Play();
                }
            }
        }

        public void Shutdown()
        {
            for (var i = 0; i < MoodCount; i++)
            {
                var p = _players[i];
                if (p != null && GodotObject.IsInstanceValid(p))
                {
                    if (p.Playing) p.Stop();
                    p.Stream = null;
                }
                _players[i] = null;
                _streams[i] = null;
            }
            ActiveLayerCount = 0;
            _realClipsBound = false;
            _root = null;
        }

        public void StopAllGameplayAudio()
        {
            _hardMuted = true;
            for (var i = 0; i < MoodCount; i++)
            {
                var p = _players[i];
                if (p != null && GodotObject.IsInstanceValid(p))
                {
                    p.VolumeDb = SilentDb;
                    if (p.Playing) p.Stop();
                }
                _weights[i] = i == 0 ? 1f : 0f;
                _gainsDb[i] = SilentDb;
            }
            ActiveLayerCount = 0;
        }

        public void ResumeGameplayAudio() => _hardMuted = false;

        public void NotifyCombatActivity(float durationSec = 5.5f) =>
            _recentCombatSec = MathF.Max(_recentCombatSec, durationSec);

        public void ResetToMood(SoundscapeMood mood)
        {
            CurrentMood = mood;
            TargetMood = mood;
            _holdTimerSec = 0f;
            var activeIdx = (int)mood;
            for (var i = 0; i < MoodCount; i++)
            {
                _weights[i] = i == activeIdx ? 1f : 0f;
                _gainsDb[i] = WeightToEqualPowerDb(_weights[i], LayerMaxDb[i]);
                SyncPlayer(i, allowPlayback: false);
            }
            ActiveLayerCount = _isDummyDriver ? 0 : 1;
        }

        public static SoundscapeMood EvaluateMood(
            float simHours, float outbreak01, string outbreakPhase,
            int nearbyZombies, int closeThreatZombies, float recentCombatSec)
        {
            if (closeThreatZombies >= 2 || (recentCombatSec > 0f && nearbyZombies >= 1))
                return SoundscapeMood.CombatTension;

            var severePhase = IsSevereOutbreakPhase(outbreakPhase);
            if (outbreak01 >= 0.45f || nearbyZombies >= 8 || severePhase)
                return SoundscapeMood.OutbreakAlert;

            var normHour = ((simHours % 24f) + 24f) % 24f;
            if (normHour < 6.0f || normHour >= 20.0f || closeThreatZombies >= 1)
                return SoundscapeMood.EerieNight;

            return SoundscapeMood.CalmDay;
        }

        public void Update(
            float simHours, float outbreak01, string outbreakPhase,
            int nearbyZombies, int closeThreatZombies, float dt,
            bool isIndoors = false, bool allowPlayback = true)
        {
            if (_hardMuted) return;
            if (dt > 0f && _recentCombatSec > 0f)
                _recentCombatSec = MathF.Max(0f, _recentCombatSec - dt);

            var desired = EvaluateMood(
                simHours, outbreak01, outbreakPhase, nearbyZombies, closeThreatZombies, _recentCombatSec);
            StepToMood(desired, dt, isIndoors, allowPlayback, immediateHoldBypass: false);
        }

        public void StepToMood(
            SoundscapeMood desired, float dt, bool isIndoors = false,
            bool allowPlayback = true, bool immediateHoldBypass = false)
        {
            if (_hardMuted) return;
            TargetMood = desired;
            var clampedDt = Math.Clamp(dt, 0f, 0.5f);

            if (desired > CurrentMood || immediateHoldBypass)
            {
                CurrentMood = desired;
                _holdTimerSec = DeescalateHoldSec;
            }
            else if (desired < CurrentMood)
            {
                _holdTimerSec -= clampedDt;
                if (_holdTimerSec <= 0f)
                {
                    CurrentMood = desired;
                    _holdTimerSec = DeescalateHoldSec * 0.5f;
                }
            }

            var rate = desired >= CurrentMood ? 2.4f : 1.15f;
            var blend = clampedDt > 0f ? 1f - MathF.Exp(-rate * clampedDt) : 1f;
            var indoorAttenDb = isIndoors ? -2.5f : 0f;
            var activeIdx = (int)CurrentMood;
            var playingCount = 0;

            for (var i = 0; i < MoodCount; i++)
            {
                var goal = i == activeIdx ? 1f : 0f;
                _weights[i] += (goal - _weights[i]) * blend;
                if (_weights[i] < 0.0005f && goal == 0f) _weights[i] = 0f;
                else if (_weights[i] > 0.9995f && goal == 1f) _weights[i] = 1f;

                var db = WeightToEqualPowerDb(_weights[i], LayerMaxDb[i] + indoorAttenDb);
                _gainsDb[i] = db;
                if (SyncPlayer(i, allowPlayback)) playingCount++;
            }
            ActiveLayerCount = playingCount;
        }

        public static float WeightToEqualPowerDb(float weight01, float maxDb)
        {
            var w = Math.Clamp(weight01, 0f, 1f);
            if (w <= 0.001f) return SilentDb;
            var equalPowerGain = MathF.Sin(w * (MathF.PI * 0.5f));
            var db = maxDb + 20f * MathF.Log10(MathF.Max(0.001f, equalPowerGain));
            return Math.Clamp(db, SilentDb, maxDb);
        }

        private bool SyncPlayer(int idx, bool allowPlayback)
        {
            var p = _players[idx];
            if (p == null || !GodotObject.IsInstanceValid(p)) return false;

            var wantPlay = allowPlayback && _gainsDb[idx] > ActiveThresholdDb;
            if (_isDummyDriver)
            {
                if (wantPlay) DummySuppressedPlays++;
                return false;
            }

            if (!wantPlay)
            {
                p.VolumeDb = SilentDb;
                if (p.Playing) p.Stop();
                return false;
            }

            if (!p.Playing && _streams[idx] != null)
            {
                p.VolumeDb = SilentDb; // Pop-free ramp-in from silence
                p.Stream = _streams[idx];
                p.Play();
            }
            p.VolumeDb = _gainsDb[idx];
            return p.Playing;
        }

        private static bool IsSevereOutbreakPhase(string phase)
        {
            if (string.IsNullOrEmpty(phase)) return false;
            return string.Equals(phase, "outbreak", StringComparison.OrdinalIgnoreCase)
                || string.Equals(phase, "surge", StringComparison.OrdinalIgnoreCase)
                || string.Equals(phase, "horde", StringComparison.OrdinalIgnoreCase)
                || string.Equals(phase, "collapse", StringComparison.OrdinalIgnoreCase);
        }

        private static AudioStreamWav BuildFallbackBed(SoundscapeMood mood)
        {
            var (baseHz, fifthRatio, pulseHz, noiseAmt, seed) = mood switch
            {
                SoundscapeMood.CalmDay => (110.0f, 1.50f, 0.25f, 0.14f, 4101),
                SoundscapeMood.EerieNight => (82.4f, 1.414f, 0.42f, 0.20f, 4102),
                SoundscapeMood.OutbreakAlert => (65.4f, 1.334f, 1.25f, 0.12f, 4103),
                _ => (73.4f, 1.50f, 2.50f, 0.10f, 4104)
            };

            const float sec = 2.0f;
            var count = (int)(SampleRateHz * sec);
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            var fade = Math.Min(512, count / 8);

            for (var i = 0; i < count; i++)
            {
                var t = i / (float)SampleRateHz;
                var lfo = 0.62f + 0.38f * MathF.Sin(Mathf.Tau * pulseHz * t);
                var pad = MathF.Sin(Mathf.Tau * baseHz * t) * 0.58f
                        + MathF.Sin(Mathf.Tau * baseHz * fifthRatio * t) * 0.26f;
                var white = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.985f + white * 0.015f; // gentle LP: kill harsh hiss on the ambient bed
                var val = (pad * lfo + lp * noiseAmt) * 0.22f;
                if (i < fade) val *= i / (float)fade;
                else if (i >= count - fade) val *= (count - 1 - i) / (float)fade;
                var s = (short)Math.Clamp((int)(val * 32767f), short.MinValue, short.MaxValue);
                pcm[i * 2] = (byte)(s & 0xFF);
                pcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }

            return new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = SampleRateHz,
                Stereo = false,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward,
                LoopBegin = 0,
                LoopEnd = count,
                Data = pcm
            };
        }
    }
}
