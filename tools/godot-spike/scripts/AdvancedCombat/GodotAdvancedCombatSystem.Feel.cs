// GodotAdvancedCombatSystem.Feel.cs — L17 combat feel polish: brief impact hit-stop,
// bow draw-tension ballistic arc preview, trap arm/trigger feedback tracking, and stamina sync.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAdvancedCombatSystem
    {
        public const float MaxHitStopSec = 0.085f;
        public const int MaxBowArcSamples = 14;

        private readonly Vector3[] _bowArcPoints = new Vector3[MaxBowArcSamples];
        private BowDrawState _bowDraw;

        public BowDrawState BowDraw => _bowDraw;
        public float HitStopRemainingSec { get; private set; }
        public bool IsHitStopActive => HitStopRemainingSec > 0f;
        public float CombatTimeScale => HitStopRemainingSec > 0f ? 0.12f : 1.0f;
        public int TrapsArmedCount { get; private set; }
        public int TrapsTriggeredCount { get; private set; }
        public float LastTrapFeedbackSec { get; private set; }

        public void TriggerHitStop(float durationSec)
        {
            var clamped = Math.Clamp(durationSec, 0.018f, MaxHitStopSec);
            HitStopRemainingSec = MathF.Max(HitStopRemainingSec, clamped);
        }

        public void BeginBowDraw(Vector3 origin, Vector3 dir, ArcheryWeaponKind kind = ArcheryWeaponKind.CompoundBow)
        {
            var normDir = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;
            _bowDraw.IsDrawing = true;
            _bowDraw.Kind = kind;
            _bowDraw.DrawElapsedSec = 0f;
            _bowDraw.Tension01 = kind == ArcheryWeaponKind.Crossbow ? 1f : BowDrawState.MinTension;
            _bowDraw.AimOrigin = origin;
            _bowDraw.AimDir = normDir;
            RebuildBowArcPreview();
        }

        public void UpdateBowDraw(float dt, Vector3 origin, Vector3 dir)
        {
            if (!_bowDraw.IsDrawing) return;
            var step = MathF.Max(0f, dt);
            _bowDraw.DrawElapsedSec += step;
            _bowDraw.AimOrigin = origin;
            if (dir.LengthSquared() > 1e-4f) _bowDraw.AimDir = dir.Normalized();

            if (_bowDraw.Kind == ArcheryWeaponKind.Crossbow)
            {
                _bowDraw.Tension01 = 1f;
            }
            else
            {
                var ramp = Math.Clamp(_bowDraw.DrawElapsedSec / BowDrawState.FullDrawSec, 0f, 1f);
                _bowDraw.Tension01 = BowDrawState.MinTension + (1f - BowDrawState.MinTension) * ramp;
                if (_bowDraw.DrawElapsedSec > BowDrawState.OverdrawStartSec)
                    SpendCombatStamina(5.5f * step, regenDelaySec: 0.35f);
            }

            RebuildBowArcPreview();
        }

        public ArrowProjectileRecord ReleaseBowDraw(bool isMounted = false)
        {
            if (!_bowDraw.IsDrawing) return default;
            var origin = _bowDraw.AimOrigin;
            var dir = _bowDraw.AimDir;
            var tension = _bowDraw.Tension01;
            var kind = _bowDraw.Kind;
            var sweetSpot = _bowDraw.IsSweetSpot;
            _bowDraw.Reset();

            var staminaCost = kind == ArcheryWeaponKind.Crossbow ? 4f : (4f + 6f * tension);
            SpendCombatStamina(staminaCost, regenDelaySec: 0.35f);
            var rec = DrawAndFireBow(origin, dir, tension, isMounted, kind == ArcheryWeaponKind.Crossbow, kind);
            if (sweetSpot) TriggerHitStop(0.022f);
            return rec;
        }

        public void CancelBowDraw() => _bowDraw.Reset();

        private void StepFeelTimers(float dt)
        {
            if (HitStopRemainingSec > 0f) HitStopRemainingSec = MathF.Max(0f, HitStopRemainingSec - dt);
            if (LastTrapFeedbackSec > 0f) LastTrapFeedbackSec = MathF.Max(0f, LastTrapFeedbackSec - dt);
        }

        private void SpendCombatStamina(float amount, float regenDelaySec)
        {
            if (amount <= 0f) return;
            _shield.BlockStamina = MathF.Max(0f, _shield.BlockStamina - amount);
            _shield.StaminaRegenDelaySec = MathF.Max(_shield.StaminaRegenDelaySec, regenDelaySec);
            _host?.MedicalNeeds?.DrainStamina(amount, regenDelaySec);
        }

        private void RebuildBowArcPreview()
        {
            var spec = ArcheryWeaponSpec.For(_bowDraw.Kind);
            var mounted = _host?.HorseRiding?.IsMounted == true;
            var vel = _bowDraw.AimDir * (spec.BaseSpeedMps * _bowDraw.Tension01 * (mounted ? 1.12f : 1f));
            var pos = _bowDraw.AimOrigin;
            var grav = 9.81f * spec.GravityScale;
            const float simDt = 0.085f;
            var count = 0;

            for (var i = 0; i < MaxBowArcSamples; i++)
            {
                vel.Y -= grav * simDt;
                pos += vel * simDt;
                var gy = SampleGroundY(pos.X, pos.Z) + 0.06f;
                if (pos.Y <= gy)
                {
                    pos.Y = gy;
                    _bowArcPoints[count++] = pos;
                    break;
                }
                _bowArcPoints[count++] = pos;
            }

            _bowDraw.ArcSampleCount = count;
            if (count > 0)
            {
                var last = _bowArcPoints[count - 1];
                var dx = last.X - _bowDraw.AimOrigin.X;
                var dz = last.Z - _bowDraw.AimOrigin.Z;
                _bowDraw.PredictedRangeM = MathF.Sqrt(dx * dx + dz * dz);
            }
            else
            {
                _bowDraw.PredictedRangeM = 0f;
            }
        }

        private void EmitCombatCallout(Vector3 pos, string text) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.CombatFeedback?.SpawnLootOrCraft(
                pos + new Vector3(0f, 1.55f, 0f), text);
    }
}
