// GodotAdvancedCombatModels.cs — Milestone G49 data models for archery/crossbows
// (including mounted horse bow bonus), grenades/RPG explosives, deployed base traps,
// timed shield block/parry state, and persistent spent shell casing piles.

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
        public float ArmTimerSec;
        public float TriggerRadiusM;
        public float Damage;
        public float ImmobilizeSec;
        public float AlertRadiusM;
        public int ImmobilizedActorId;
    }

    public struct ShieldParryState
    {
        public const float MaxStamina = 100f;
        public const float ParryWindowSec = 0.22f;
        public const float BlockMitigation = 0.75f;
        public const float CounterStaggerSec = 1.40f;

        public bool ShieldActive;
        public float BlockStamina;
        public float BlockElapsedSec;
        public int TotalParries;
        public int TotalBlocks;
        public bool LastStaggerTriggered;

        public void Reset()
        {
            ShieldActive = false;
            BlockStamina = MaxStamina;
            BlockElapsedSec = 0f;
            LastStaggerTriggered = false;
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
        bool Ok, bool BowMountedOk, bool RpgBlastOk, bool TrapsOk, bool ShieldParryOk, bool CasingPilesOk)
    {
        public string FormatSmokeLine() =>
            $"[AdvancedCombat] SelfTest={(Ok ? "PASS" : "FAIL")} BowMountedOk={BowMountedOk} " +
            $"RpgBlastOk={RpgBlastOk} TrapsOk={TrapsOk} ShieldParryOk={ShieldParryOk} CasingPilesOk={CasingPilesOk}";
    }
}
