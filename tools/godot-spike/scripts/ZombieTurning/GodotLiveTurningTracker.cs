// GodotLiveTurningTracker.cs — Lane L13 deterministic live civilian-to-zombie turning progression:
// Healthy -> Bitten -> Feverish -> Collapse -> Reanimate with monotonic _InfectedProgress,
// progressive _BloodAmount, posture pitch collapse, Zombie.Rise groan trigger, Gore shader sync,
// and Tier-1 TurnRules.CanTurn headshot-immunity abort. Zero per-frame allocations.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.AI.Turning;
using Zombera.Sim;

namespace Zombera.GodotSpike.ZombieTurning
{
    public enum LiveTurningStage : byte
    {
        Healthy = 0,
        Bitten = 1,
        Feverish = 2,
        Collapse = 3,
        Reanimate = 4
    }

    public readonly record struct LiveTurningTiming(
        float BittenSec, float FeverishSec, float CollapseSec, float ReanimateSec)
    {
        public static readonly LiveTurningTiming Default = new(4.0f, 5.0f, 2.5f, GodotTurningCorpseAnimator.RiseDurationSec);
    }

    public readonly record struct LiveTurningSnapshot(
        string UnitId,
        int PersonId,
        LiveTurningStage Stage,
        float StageProgress01,
        float InfectedProgress,
        float BloodAmount,
        float TorsoPitchRad,
        float TremorAmplitude,
        bool GroanTriggered,
        string LastAudioKey,
        bool AbortedByHeadshot,
        bool Completed);

    public sealed class GodotLiveTurningTracker
    {
        public const int MaxTrackedCivilians = 32;

        private struct TrackedSlot
        {
            public bool Active;
            public ReanimationRecord Record;
            public Vector3 Position;
            public float YawRad;
            public LiveTurningStage Stage;
            public LiveTurningTiming Timing;
            public float StageElapsedSec;
            public float BiteSeverity;
            public float InfectedProgress;
            public float BloodAmount;
            public float TorsoPitchRad;
            public float TremorAmplitude;
            public bool GroanTriggered;
            public bool HeadDestroyed;
            public bool AbortedByHeadshot;
            public bool Completed;
            public string LastAudioKey;
        }

        private readonly TrackedSlot[] _slots = new TrackedSlot[MaxTrackedCivilians];
        private int _cursor;

        public event Action<string, LiveTurningStage, Vector3, string> OnStageAudioTriggered;
        public event Action<string, Vector3, string> OnLiveTurningGroan;
        public event Action<ReanimationRecord> OnLiveTurnCompleted;

        public int ActiveCount { get; private set; }
        public int GroanTriggersTotal { get; private set; }
        public int CompletedTurnsTotal { get; private set; }
        public int HeadshotAbortsTotal { get; private set; }

        public void RegisterHealthy(
            string unitId, int personId, RigGender gender, string hair,
            string[] garments, SimVec3 position, float yawRad, LiveTurningTiming? timing = null)
        {
            var idx = FindOrAllocateSlot(unitId);
            _slots[idx] = new TrackedSlot
            {
                Active = true,
                Record = new ReanimationRecord(unitId, gender, hair ?? "", garments ?? Array.Empty<string>(), personId),
                Position = new Vector3(position.x, position.y, position.z),
                YawRad = yawRad,
                Stage = LiveTurningStage.Healthy,
                Timing = timing ?? LiveTurningTiming.Default,
                StageElapsedSec = 0f,
                BiteSeverity = 0f,
                InfectedProgress = 0f,
                BloodAmount = 0f,
                TorsoPitchRad = 0f,
                TremorAmplitude = 0f,
                GroanTriggered = false,
                HeadDestroyed = false,
                AbortedByHeadshot = false,
                Completed = false,
                LastAudioKey = ""
            };
            RecountActive();
        }

        public bool InflictBite(string unitId, float severity = 0.65f)
        {
            var idx = FindActiveSlot(unitId);
            if (idx < 0 || _slots[idx].Stage != LiveTurningStage.Healthy || _slots[idx].HeadDestroyed) return false;
            ref var s = ref _slots[idx];
            s.BiteSeverity = Math.Clamp(severity, 0.2f, 1.0f);
            EnterStage(ref s, LiveTurningStage.Bitten);
            EvaluateStageCurves(ref s);
            return true;
        }

        public bool NotifyHeadDestroyed(string unitId)
        {
            var idx = FindActiveSlot(unitId);
            if (idx < 0) return false;
            ref var s = ref _slots[idx];
            s.HeadDestroyed = true;
            if (!TurnRules.CanTurn(headDestroyed: true, alreadyTurned: s.Completed))
            {
                s.AbortedByHeadshot = true;
                s.Active = false;
                HeadshotAbortsTotal++;
                RecountActive();
            }
            return true;
        }

        public void Step(
            float dt,
            GodotGoreAndRagdollSystem goreSystem = null,
            List<ReanimationRecord> newlyReanimatedOut = null)
        {
            if (dt <= 0f) return;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;
                AdvanceSlot(ref _slots[i], dt, goreSystem, newlyReanimatedOut);
            }
            RecountActive();
        }

        public bool TryGetSnapshot(string unitId, out LiveTurningSnapshot snap)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Record.UnitId != unitId) continue;
                var s = _slots[i];
                var dur = ResolveStageDuration(s.Stage, s.Timing);
                var p01 = dur > 0.001f ? Math.Clamp(s.StageElapsedSec / dur, 0f, 1f) : (s.Completed ? 1f : 0f);
                snap = new LiveTurningSnapshot(
                    s.Record.UnitId, s.Record.PersonId, s.Stage, p01,
                    s.InfectedProgress, s.BloodAmount, s.TorsoPitchRad, s.TremorAmplitude,
                    s.GroanTriggered, s.LastAudioKey ?? "", s.AbortedByHeadshot, s.Completed);
                return true;
            }
            snap = default;
            return false;
        }

        public void Clear()
        {
            Array.Clear(_slots, 0, _slots.Length);
            _cursor = 0;
            ActiveCount = 0;
        }

        private void AdvanceSlot(
            ref TrackedSlot s, float dt,
            GodotGoreAndRagdollSystem goreSystem, List<ReanimationRecord> newlyReanimatedOut)
        {
            if (s.Stage == LiveTurningStage.Healthy) return;
            if (s.HeadDestroyed && !TurnRules.CanTurn(headDestroyed: true, alreadyTurned: s.Completed))
            {
                s.AbortedByHeadshot = true;
                s.Active = false;
                HeadshotAbortsTotal++;
                return;
            }

            var remaining = dt;
            for (var guard = 0; guard < 5 && remaining > 0f && s.Active; guard++)
            {
                var dur = MathF.Max(0.05f, ResolveStageDuration(s.Stage, s.Timing));
                var leftInStage = dur - s.StageElapsedSec;
                if (remaining < leftInStage)
                {
                    s.StageElapsedSec += remaining;
                    remaining = 0f;
                    EvaluateStageCurves(ref s);
                }
                else
                {
                    remaining -= leftInStage;
                    s.StageElapsedSec = dur;
                    EvaluateStageCurves(ref s);
                    AdvanceNextStage(ref s, newlyReanimatedOut);
                }
            }

            goreSystem?.ApplyTurningVisuals(s.Record.PersonId, s.InfectedProgress, s.BloodAmount);
        }

        private void AdvanceNextStage(ref TrackedSlot s, List<ReanimationRecord> newlyReanimatedOut)
        {
            if (s.Stage == LiveTurningStage.Bitten) { EnterStage(ref s, LiveTurningStage.Feverish); return; }
            if (s.Stage == LiveTurningStage.Feverish) { EnterStage(ref s, LiveTurningStage.Collapse); return; }
            if (s.Stage == LiveTurningStage.Collapse)
            {
                if (!TurnRules.CanTurn(s.HeadDestroyed, s.Completed))
                {
                    s.AbortedByHeadshot = true;
                    s.Active = false;
                    HeadshotAbortsTotal++;
                    return;
                }
                EnterStage(ref s, LiveTurningStage.Reanimate);
                return;
            }
            if (s.Stage == LiveTurningStage.Reanimate)
            {
                s.InfectedProgress = 1.0f;
                s.Completed = true;
                s.Active = false;
                CompletedTurnsTotal++;
                newlyReanimatedOut?.Add(s.Record);
                OnLiveTurnCompleted?.Invoke(s.Record);
            }
        }

        private void EnterStage(ref TrackedSlot s, LiveTurningStage next)
        {
            s.Stage = next;
            s.StageElapsedSec = 0f;
            var audioKey = ResolveStageAudioKey(next);
            s.LastAudioKey = audioKey;
            if (!string.IsNullOrEmpty(audioKey))
                OnStageAudioTriggered?.Invoke(s.Record.UnitId, next, s.Position, audioKey);

            if (next == LiveTurningStage.Reanimate && !s.GroanTriggered)
            {
                s.GroanTriggered = true;
                GroanTriggersTotal++;
                OnLiveTurningGroan?.Invoke(s.Record.UnitId, s.Position, GodotZombieTurningModels.RiseAudioKey);
            }
        }

        private static void EvaluateStageCurves(ref TrackedSlot s)
        {
            var dur = MathF.Max(0.05f, ResolveStageDuration(s.Stage, s.Timing));
            var t = Math.Clamp(s.StageElapsedSec / dur, 0f, 1f);
            var sevScale = Mathf.Lerp(0.86f, 1.12f, s.BiteSeverity);
            switch (s.Stage)
            {
                case LiveTurningStage.Bitten:
                    s.InfectedProgress = Mathf.Lerp(0.08f, 0.28f, t);
                    s.BloodAmount = Math.Clamp(Mathf.Lerp(0.18f, 0.36f, t) * sevScale, 0f, 1f);
                    s.TorsoPitchRad = Mathf.Lerp(0.04f, 0.14f, t);
                    s.TremorAmplitude = 0.14f;
                    break;
                case LiveTurningStage.Feverish:
                    s.InfectedProgress = Mathf.Lerp(0.28f, 0.68f, t);
                    s.BloodAmount = Math.Clamp(Mathf.Lerp(0.36f, 0.56f, t) * sevScale, 0f, 1f);
                    s.TorsoPitchRad = Mathf.Lerp(0.14f, 0.34f, t);
                    s.TremorAmplitude = Mathf.Lerp(0.20f, 0.56f, t);
                    break;
                case LiveTurningStage.Collapse:
                    s.InfectedProgress = Mathf.Lerp(0.68f, 0.90f, t);
                    s.BloodAmount = Math.Clamp(Mathf.Lerp(0.56f, 0.72f, t) * sevScale, 0f, 1f);
                    s.TorsoPitchRad = Mathf.Lerp(0.34f, Mathf.Pi * 0.5f, t * t);
                    s.TremorAmplitude = Mathf.Lerp(0.56f, 0.92f, t);
                    break;
                case LiveTurningStage.Reanimate:
                    var smooth = t * t * (3f - 2f * t);
                    s.InfectedProgress = Mathf.Lerp(0.90f, 1.00f, smooth);
                    s.BloodAmount = Math.Clamp(Mathf.Lerp(0.72f, 0.86f, smooth) * sevScale, 0f, 1f);
                    s.TorsoPitchRad = Mathf.Lerp(Mathf.Pi * 0.5f, 0.16f, smooth);
                    s.TremorAmplitude = (1f - smooth) * 0.42f;
                    break;
            }
        }

        private static float ResolveStageDuration(LiveTurningStage stage, LiveTurningTiming timing) => stage switch
        {
            LiveTurningStage.Bitten => timing.BittenSec,
            LiveTurningStage.Feverish => timing.FeverishSec,
            LiveTurningStage.Collapse => timing.CollapseSec,
            LiveTurningStage.Reanimate => timing.ReanimateSec,
            _ => 0f
        };

        private static string ResolveStageAudioKey(LiveTurningStage stage) => stage switch
        {
            LiveTurningStage.Bitten => GodotZombieTurningModels.BittenAudioKey,
            LiveTurningStage.Feverish => GodotZombieTurningModels.FeverishAudioKey,
            LiveTurningStage.Collapse => GodotZombieTurningModels.CollapseAudioKey,
            LiveTurningStage.Reanimate => GodotZombieTurningModels.RiseAudioKey,
            _ => ""
        };

        private int FindActiveSlot(string unitId)
        {
            for (var i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].Record.UnitId == unitId) return i;
            return -1;
        }

        private int FindOrAllocateSlot(string unitId)
        {
            for (var i = 0; i < _slots.Length; i++)
                if (_slots[i].Record.UnitId == unitId) return i;
            for (var i = 0; i < _slots.Length; i++)
                if (!_slots[i].Active) return i;
            return _cursor++ % MaxTrackedCivilians;
        }

        private void RecountActive()
        {
            var c = 0;
            for (var i = 0; i < _slots.Length; i++) if (_slots[i].Active) c++;
            ActiveCount = c;
        }
    }
}
