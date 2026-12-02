// GodotAdvancedCombatModels.cs — Milestone G49 / L17 data models for archery/crossbows
// (with draw-tension arc preview & mounted horse bonus), grenades/RPG explosives, deployed base traps
// (with arm/trigger feedback), timed shield block/parry stagger & hit-stop, and spent shell casings.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum ArcheryWeaponKind : byte { RecurveBow = 0, CompoundBow = 1, Crossbow = 2 }
    public enum DeployedTrapKind : byte { BearTrap = 0, SpikedBoard = 1, TripwireMine = 2, TinCanAlarm = 3 }
    public enum ShellCasingCaliber : byte { Pistol9mm = 0, Rifle556 = 1, Rifle762 = 2, Shotgun12ga = 3 }

    public readonly record struct ArcheryWeaponSpec(
        ArcheryWeaponKind Kind,
        float BaseSpeedMps,
        float BaseDamage,
        float NoiseRadiusM,
        float GravityScale,
        float MountedDamageMult)
    {
        public static ArcheryWeaponSpec For(ArcheryWeaponKind kind) => kind switch
        {
            ArcheryWeaponKind.CompoundBow => new(kind, 56f, 64f, 6.0f, 0.85f, 1.28f),
            ArcheryWeaponKind.Crossbow => new(kind, 72f, 82f, 6.5f, 0.65f, 1.20f),
            _ => new(ArcheryWeaponKind.RecurveBow, 42f, 48f, 6.0f, 1.00f, 1.25f)
        };
    }

    public struct BowDrawState
    {
        public const float MinTension = 0.35f;
        public const float FullDrawSec = 0.72f;
        public const float SweetSpotThreshold = 0.88f;
        public const float OverdrawStartSec = 2.20f;

        public bool IsDrawing;
        public ArcheryWeaponKind Kind;
        public float DrawElapsedSec;
        public float Tension01;
        public Vector3 AimOrigin;
        public Vector3 AimDir;
        public float PredictedRangeM;
        public int ArcSampleCount;

        public readonly bool IsSweetSpot => IsDrawing && Tension01 >= SweetSpotThreshold;

        public void Reset()
        {
            IsDrawing = false;
            DrawElapsedSec = 0f;
            Tension01 = 0f;
            PredictedRangeM = 0f;
            ArcSampleCount = 0;
        }
    }

    public struct ArrowProjectileRecord
    {
        public bool Active;
        public bool Stuck;
        public bool Recoverable;
        public bool IsCrossbow;
        public bool IsMountedShot;
        public Vector3 Pos;
        public Vector3 Vel;
        public Vector3 Dir;
        public float Damage;
        public float NoiseRadiusM;
        public float GravityScale;
        public float AgeSec;
    }

    public struct ExplosiveProjectileRecord
    {
        public bool Active;
        public bool IsRpg;
        public Vector3 Pos;
        public Vector3 Vel;
        public float FuseRemainingSec;
        public float BlastRadiusM;
        public float BlastDamage;
        public int Bounces;
    }

    public struct BlastRingRecord
    {
        public bool Active;
        public Vector3 Pos;
        public float AgeSec;
        public float MaxRadiusM;
    }

    public struct DeployedTrapRecord
    {
        public int Id;
        public bool Active;
        public bool Armed;
        public bool Triggered;
        public DeployedTrapKind Kind;
        public Vector3 Pos;
        public float ArmDurationSec;
        public float ArmTimerSec;
        public float TriggerRadiusM;
        public float Damage;
        public float ImmobilizeSec;
        public float AlertRadiusM;
        public int ImmobilizedActorId;

        public readonly float ArmProgress01 =>
            Armed ? 1f : (ArmDurationSec > 0.001f ? Math.Clamp(1f - ArmTimerSec / ArmDurationSec, 0f, 1f) : 1f);
    }

    public struct ShieldParryState
    {
        public const float MaxStamina = 100f;
        public const float ParryWindowSec = 0.22f;
        public const float BlockMitigation = 0.75f;
        public const float CounterStaggerSec = 1.40f;
        public const float ParryStaminaCost = 5f;
        public const float BlockBaseStaminaCost = 12f;
        public const float ParryRegenDelaySec = 0.12f;
        public const float BlockRegenDelaySec = 0.50f;
        public const float GuardBreakRegenDelaySec = 0.95f;

        public bool ShieldActive;
        public float BlockStamina;
        public float BlockElapsedSec;
        public int TotalParries;
        public int TotalBlocks;
        public bool LastStaggerTriggered;
        public float CounterStaggerRemainingSec;
        public float ParryFeedbackSec;
        public float StaminaRegenDelaySec;
        public bool GuardBroken;

        public readonly bool IsInParryWindow =>
            ShieldActive && BlockElapsedSec <= ParryWindowSec && BlockStamina >= ParryStaminaCost;

        public readonly bool IsCounterStaggerActive => CounterStaggerRemainingSec > 0f;

        public void Reset()
        {
            ShieldActive = false;
            BlockStamina = MaxStamina;
            BlockElapsedSec = 0f;
            LastStaggerTriggered = false;
            CounterStaggerRemainingSec = 0f;
            ParryFeedbackSec = 0f;
            StaminaRegenDelaySec = 0f;
            GuardBroken = false;
        }
    }

    public struct ShellCasingRecord
    {
        public bool Active;
        public Vector3 Pos;
        public float YawRad;
        public ShellCasingCaliber Caliber;
    }

    public readonly record struct ExplosiveDetonationResult(
        Vector3 BlastPos, float RadiusM, bool DamagedBuilding, bool IgnitedFire, bool TriggeredGore);

    public readonly record struct TrapTriggerResult(
        bool Triggered, DeployedTrapKind Kind, float Damage, float ImmobilizeSec,
        bool BleedApplied, float AlertRadiusM, bool DetonatedExplosive);

    public sealed record AdvancedCombatSelfTestResult(
        bool Ok, bool BowMountedOk, bool RpgBlastOk, bool TrapsOk,
        bool ShieldParryOk, bool CasingPilesOk, bool ParryTrapOk = true)
    {
        public string FormatSmokeLine() =>
            $"[AdvancedCombat] SelfTest={(Ok ? "PASS" : "FAIL")} BowMountedOk={BowMountedOk} " +
            $"RpgBlastOk={RpgBlastOk} TrapsOk={TrapsOk} ShieldParryOk={ShieldParryOk} " +
            $"CasingPilesOk={CasingPilesOk} ParryTrapOk={ParryTrapOk}";
    }
}
