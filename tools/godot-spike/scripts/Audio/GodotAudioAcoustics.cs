// GodotAudioAcoustics.cs — Lane L18 Dummy-driver guard & Indoor vs Outdoor Weapon/Weather Acoustics:
// - GodotAudioDriverGuard: zero-warning, zero-CPU Dummy (--audio-driver Dummy / --headless) detection & safe AudioServer bus helpers
// - GodotIndoorAcousticsController: indoor gunshot reflection vs open-air crack+tail specs, zero-alloc delayed tail queue,
//   and conditional AudioServer DSP bus effects (SFX indoor reverb + Ambience low-pass filter, skipped in Dummy mode).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct WeaponAcousticSpec
    {
        public readonly bool IsIndoors;
        public readonly string ModeLabel;
        public readonly float PrimaryVolumeOffsetDb;
        public readonly float PrimaryCutoffHz;
        public readonly float PrimaryMaxDistanceM;
        public readonly string TailCueKey;
        public readonly float TailDelaySec;
        public readonly float TailVolumeDb;
        public readonly float TailPitchScale;
        public readonly float TailMaxDistanceM;
        public readonly float TailCutoffHz;

        public WeaponAcousticSpec(
            bool isIndoors, string modeLabel, float primaryVolOffsetDb, float primaryCutoffHz,
            float primaryMaxDistanceM, string tailCueKey, float tailDelaySec,
            float tailVolumeDb, float tailPitchScale, float tailMaxDistanceM, float tailCutoffHz)
        {
            IsIndoors = isIndoors;
            ModeLabel = modeLabel;
            PrimaryVolumeOffsetDb = primaryVolOffsetDb;
            PrimaryCutoffHz = primaryCutoffHz;
            PrimaryMaxDistanceM = primaryMaxDistanceM;
            TailCueKey = tailCueKey;
            TailDelaySec = tailDelaySec;
            TailVolumeDb = tailVolumeDb;
            TailPitchScale = tailPitchScale;
            TailMaxDistanceM = tailMaxDistanceM;
            TailCutoffHz = tailCutoffHz;
        }
    }

    public struct PendingAcousticTail
    {
        public bool Active;
        public float DelaySec;
        public string CueKey;
        public Vector3 WorldPos;
        public float VolumeDb;
        public float PitchScale;
        public float MaxDistanceM;
        public float CutoffHz;
    }

    public static class GodotAudioDriverGuard
    {
        public static bool IsDummyDriverName(string driverName) =>
            string.IsNullOrWhiteSpace(driverName) ||
            string.Equals(driverName.Trim(), "Dummy", StringComparison.OrdinalIgnoreCase);

        public static bool DetectDummyOrHeadless()
        {
            try
            {
                if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase))
                    return true;
                return IsDummyDriverName(AudioServer.GetDriverName());
            }
            catch
            {
                return true;
            }
        }

        public static string SafeGetDriverName()
        {
            try { return AudioServer.GetDriverName() ?? "Dummy"; }
            catch { return "Dummy"; }
        }

        public static bool TryGetValidBusIndex(string busName, out int index)
        {
            index = -1;
            if (string.IsNullOrWhiteSpace(busName)) return false;
            try
            {
                var count = AudioServer.BusCount;
                if (count <= 0) return false;
                var idx = AudioServer.GetBusIndex(busName);
                if (idx < 0 || idx >= count) return false;
                index = idx;
                return true;
            }
            catch { return false; }
        }

        public static string ResolveSafeBus(string preferredBus) =>
            TryGetValidBusIndex(preferredBus, out _) ? preferredBus : "Master";

        public static bool EnsureBusSafe(string busName, string sendTo)
        {
            if (string.IsNullOrWhiteSpace(busName)) return false;
            try
            {
                var idx = AudioServer.GetBusIndex(busName);
                if (idx < 0)
                {
                    idx = AudioServer.BusCount;
                    AudioServer.AddBus(idx);
                    AudioServer.SetBusName(idx, busName);
                }
                if (idx > 0 && idx < AudioServer.BusCount && TryGetValidBusIndex(sendTo, out _))
                    AudioServer.SetBusSend(idx, sendTo);
                return idx >= 0 && idx < AudioServer.BusCount;
            }
            catch { return false; }
        }

        public static void SetBusLinearVolumeSafe(string busName, float linear01)
        {
            if (!TryGetValidBusIndex(busName, out var idx)) return;
            var muted = linear01 <= 0.01f;
            AudioServer.SetBusMute(idx, muted);
            AudioServer.SetBusVolumeDb(idx, muted ? -80f : Mathf.LinearToDb(Math.Clamp(linear01, 0.01f, 1.0f)));
        }
    }

    public sealed class GodotIndoorAcousticsController
    {
        public const float OutdoorAmbienceCutoffHz = 18000f;
        public const float IndoorAmbienceCutoffHz = 1250f;
        public const float IndoorSfxReverbWet = 0.28f;
        private const int MaxPendingTails = 4;

        private readonly PendingAcousticTail[] _tails = new PendingAcousticTail[MaxPendingTails];
        private bool _isDummyDriver;
        private int _sfxBusIdx = -1;
        private int _ambBusIdx = -1;
        private int _sfxReverbEffectIdx = -1;
        private int _ambLowPassEffectIdx = -1;
        private AudioEffectReverb _sfxReverb;
        private AudioEffectLowPassFilter _ambLowPass;

        public float CurrentAmbienceCutoffHz { get; private set; } = OutdoorAmbienceCutoffHz;
        public float CurrentIndoorReverbWet { get; private set; }
        public string LastWeaponAcousticMode { get; private set; } = "none";
        public int ScheduledTailCount { get; private set; }
        public int DispatchedTailCount { get; private set; }
        public bool BusEffectsAttached => _sfxReverbEffectIdx >= 0 || _ambLowPassEffectIdx >= 0;

        public void Initialize(bool isDummyDriver)
        {
            _isDummyDriver = isDummyDriver;
            CurrentAmbienceCutoffHz = OutdoorAmbienceCutoffHz;
            CurrentIndoorReverbWet = 0f;
            if (_isDummyDriver) return; // Zero DSP overhead & zero bus mutations under Dummy driver

            AttachSfxReverb();
            AttachAmbienceLowPass();
        }

        public void Shutdown()
        {
            ClearPendingTails();
            RemoveBusEffectSafe(_sfxBusIdx, _sfxReverbEffectIdx);
            RemoveBusEffectSafe(_ambBusIdx, _ambLowPassEffectIdx);
            _sfxBusIdx = -1; _ambBusIdx = -1;
            _sfxReverbEffectIdx = -1; _ambLowPassEffectIdx = -1;
            _sfxReverb = null; _ambLowPass = null;
            CurrentAmbienceCutoffHz = OutdoorAmbienceCutoffHz;
            CurrentIndoorReverbWet = 0f;
        }

        public static bool IsWeaponFireCue(string cueKey) =>
            cueKey == "gunshot" || cueKey == "pistol_shot" || cueKey == "rifle_shot" ||
            cueKey == "shotgun_shot" || cueKey == "sniper_shot";

        public WeaponAcousticSpec ResolveWeaponSpec(string cueKey, bool isIndoors)
        {
            var isSuppressed = cueKey == "sniper_shot";
            if (isIndoors)
            {
                LastWeaponAcousticMode = "indoor_reflection";
                return new WeaponAcousticSpec(
                    isIndoors: true,
                    modeLabel: "indoor_reflection",
                    primaryVolOffsetDb: isSuppressed ? -2.0f : 1.5f,
                    primaryCutoffHz: 6800f,
                    primaryMaxDistanceM: isSuppressed ? 42f : 86f,
                    tailCueKey: "gunshot_indoor_reflect",
                    tailDelaySec: 0.028f,
                    tailVolumeDb: isSuppressed ? -14.0f : -7.5f,
                    tailPitchScale: 0.96f,
                    tailMaxDistanceM: 48f,
                    tailCutoffHz: 3400f);
            }

            LastWeaponAcousticMode = "open_air_crack_tail";
            return new WeaponAcousticSpec(
                isIndoors: false,
                modeLabel: "open_air_crack_tail",
                primaryVolOffsetDb: isSuppressed ? -3.0f : 0.0f,
                primaryCutoffHz: 9600f,
                primaryMaxDistanceM: isSuppressed ? 55f : 140f,
                tailCueKey: "gunshot_outdoor_tail",
                tailDelaySec: 0.062f,
                tailVolumeDb: isSuppressed ? -16.0f : -6.5f,
                tailPitchScale: 0.78f,
                tailMaxDistanceM: isSuppressed ? 65f : 168f,
                tailCutoffHz: 2600f);
        }

        public void QueueWeaponTail(WeaponAcousticSpec spec, Vector3 worldPos)
        {
            var slotIdx = 0;
            var bestDelay = float.MaxValue;
            for (var i = 0; i < MaxPendingTails; i++)
            {
                if (!_tails[i].Active) { slotIdx = i; break; }
                if (_tails[i].DelaySec < bestDelay) { bestDelay = _tails[i].DelaySec; slotIdx = i; }
            }
            _tails[slotIdx] = new PendingAcousticTail
            {
                Active = true,
                DelaySec = spec.TailDelaySec,
                CueKey = spec.TailCueKey,
                WorldPos = worldPos,
                VolumeDb = spec.TailVolumeDb,
                PitchScale = spec.TailPitchScale,
                MaxDistanceM = spec.TailMaxDistanceM,
                CutoffHz = spec.TailCutoffHz
            };
            ScheduledTailCount++;
        }

        public void Update(bool isIndoors, float dt, Action<PendingAcousticTail> onTailReady)
        {
            var blend = dt > 0f ? 1f - MathF.Exp(-6.0f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            var targetCutoff = isIndoors ? IndoorAmbienceCutoffHz : OutdoorAmbienceCutoffHz;
            var targetWet = isIndoors ? IndoorSfxReverbWet : 0f;
            CurrentAmbienceCutoffHz += (targetCutoff - CurrentAmbienceCutoffHz) * blend;
            CurrentIndoorReverbWet += (targetWet - CurrentIndoorReverbWet) * blend;

            if (!_isDummyDriver) SyncBusEffects(isIndoors);
            if (dt <= 0f) return;

            for (var i = 0; i < MaxPendingTails; i++)
            {
                if (!_tails[i].Active) continue;
                _tails[i].DelaySec -= dt;
                if (_tails[i].DelaySec > 0f) continue;
                var ready = _tails[i];
                _tails[i].Active = false;
                DispatchedTailCount++;
                onTailReady?.Invoke(ready);
            }
        }

        private void ClearPendingTails()
        {
            for (var i = 0; i < MaxPendingTails; i++) _tails[i].Active = false;
        }

        private void AttachSfxReverb()
        {
            if (!GodotAudioDriverGuard.TryGetValidBusIndex("SFX", out _sfxBusIdx)) return;
            try
            {
                _sfxReverb = new AudioEffectReverb
                {
                    RoomSize = 0.26f,
                    Damping = 0.44f,
                    Spread = 0.72f,
                    Dry = 0.94f,
                    Wet = 0f,
                    PredelayMsec = 18f,
                    PredelayFeedback = 0.16f
                };
                _sfxReverbEffectIdx = AudioServer.GetBusEffectCount(_sfxBusIdx);
                AudioServer.AddBusEffect(_sfxBusIdx, _sfxReverb, _sfxReverbEffectIdx);
                AudioServer.SetBusEffectEnabled(_sfxBusIdx, _sfxReverbEffectIdx, false);
            }
            catch { _sfxReverb = null; _sfxReverbEffectIdx = -1; }
        }

        private void AttachAmbienceLowPass()
        {
            if (!GodotAudioDriverGuard.TryGetValidBusIndex("Ambience", out _ambBusIdx)) return;
            try
            {
                _ambLowPass = new AudioEffectLowPassFilter
                {
                    CutoffHz = OutdoorAmbienceCutoffHz,
                    Resonance = 0.52f
                };
                _ambLowPassEffectIdx = AudioServer.GetBusEffectCount(_ambBusIdx);
                AudioServer.AddBusEffect(_ambBusIdx, _ambLowPass, _ambLowPassEffectIdx);
                AudioServer.SetBusEffectEnabled(_ambBusIdx, _ambLowPassEffectIdx, false);
            }
            catch { _ambLowPass = null; _ambLowPassEffectIdx = -1; }
        }

        private void SyncBusEffects(bool isIndoors)
        {
            if (_sfxReverb != null && _sfxBusIdx >= 0 && _sfxReverbEffectIdx >= 0 &&
                _sfxReverbEffectIdx < AudioServer.GetBusEffectCount(_sfxBusIdx))
            {
                var enableReverb = isIndoors || CurrentIndoorReverbWet > 0.01f;
                _sfxReverb.Wet = CurrentIndoorReverbWet;
                AudioServer.SetBusEffectEnabled(_sfxBusIdx, _sfxReverbEffectIdx, enableReverb);
            }
            if (_ambLowPass != null && _ambBusIdx >= 0 && _ambLowPassEffectIdx >= 0 &&
                _ambLowPassEffectIdx < AudioServer.GetBusEffectCount(_ambBusIdx))
            {
                var enableLp = isIndoors || CurrentAmbienceCutoffHz < OutdoorAmbienceCutoffHz - 250f;
                _ambLowPass.CutoffHz = Math.Clamp(CurrentAmbienceCutoffHz, 650f, OutdoorAmbienceCutoffHz);
                AudioServer.SetBusEffectEnabled(_ambBusIdx, _ambLowPassEffectIdx, enableLp);
            }
        }

        private static void RemoveBusEffectSafe(int busIdx, int effectIdx)
        {
            if (busIdx < 0 || effectIdx < 0) return;
            try
            {
                if (busIdx < AudioServer.BusCount && effectIdx < AudioServer.GetBusEffectCount(busIdx))
                    AudioServer.RemoveBusEffect(busIdx, effectIdx);
            }
            catch { /* safe shutdown */ }
        }
    }
}
