// Central home for every tuning number used by the health rules.
using System;

namespace Zombera.Health
{
    public static class HealthTuning
    {
        public const float BaseMaxHp = 100f;
        public const float BloodMax = 100f;
        public const float HeadMax = 35f;
        public const float TorsoMax = 45f;
        public const float ArmMax = 35f;
        public const float LegMax = 40f;

        // Wound profile table: stun share, bleed per wound HP, crit L1/L100, downed x, bias.
        public static readonly WoundProfile GenericProfile =
            new WoundProfile(0.30f, 0.005f, 0.03f, 0.10f, 1.0f, WoundBias.Mixed);
        public static readonly WoundProfile BluntProfile =
            new WoundProfile(0.60f, 0.00175f, 0.02f, 0.08f, 0.75f, WoundBias.Subdue);
        public static readonly WoundProfile BladeProfile =
            new WoundProfile(0.10f, 0.006f, 0.08f, 0.15f, 1.5f, WoundBias.Kill);
        public static readonly WoundProfile PierceProfile =
            new WoundProfile(0.10f, 0.0072f, 0.04f, 0.15f, 1.5f, WoundBias.Kill);
        public static readonly WoundProfile BulletProfile =
            new WoundProfile(0.05f, 0.005f, 0.08f, 0.15f, 2.0f, WoundBias.Kill);
        public static readonly WoundProfile ExplosiveProfile =
            new WoundProfile(0.30f, 0.008f, 0.10f, 0.10f, 1.5f, WoundBias.Kill);
        public static readonly WoundProfile FireProfile =
            new WoundProfile(0f, 0f, 0f, 0f, 1.0f, WoundBias.Mixed);
        public static readonly WoundProfile UnarmedProfile =
            new WoundProfile(0.80f, 0f, 0.005f, 0.02f, 0.5f, WoundBias.Subdue);
        public static readonly WoundProfile ElectricProfile =
            new WoundProfile(1.00f, 0f, 0f, 0f, 0f, WoundBias.SubdueOnly);
        public static readonly WoundProfile ZombieClawProfile =
            new WoundProfile(0.25f, 0.004f, 0f, 0f, 1.0f, WoundBias.Feed);
        public static readonly WoundProfile ZombieBiteProfile =
            new WoundProfile(0f, 0.010f, 0f, 0f, 1.5f, WoundBias.Feed);
        public static readonly WoundProfile ImpactProfile =
            new WoundProfile(0.50f, 0.003f, 0f, 0f, 1.0f, WoundBias.Mixed);

        public const float HeadStunBonus = 0.2f;
        public const float DownedStunAsWound = 0.25f;
        public const float LimbWoundCapFactor = 2f;
        public const float LimbSpillShare = 0.5f;

        // Mutable so the tuning sweep and the P1 config can set it: bleed x (1 + bonus x skill).
        public static float BleedSkillBonus = 0.25f;
        public const float KnockoutBlood = 40f;
        public const float BleedOutReserve = 40f;
        public const float WoundedBlood = 70f;
        public const float WoundedPartFraction = 0.5f;
        public const float RecentWakeWindow = 300f;
        public const float RecentKoMinL1 = 45f;
        public const float RecentKoMinL100 = 20f;
        public const float FreshKoMinL1 = 60f;
        public const float FreshKoMinL100 = 30f;
        public const float GroggySeconds = 20f;
        public const float WakeVitalFraction = 0.05f;
        public const float WakeBloodL1 = 30f;
        public const float WakeBloodL100 = -20f;
        public const float ClotHalfLifeL1 = 120f;
        public const float ClotHalfLifeL100 = 60f;
        public const float BleedStopThreshold = 0.01f;
        public const float StunRecoverL1 = 1f;
        public const float StunRecoverL100 = 2f;
        public const float OutHealL1 = 0.25f;
        public const float OutHealL100 = 0.6f;
        public const float WoundHealL1 = 0.10f;
        public const float WoundHealL100 = 0.25f;
        public const float BloodRegenPerHour = 5f;
        public const float CrippledRestoreFraction = 0.3f;
        public const float SplintedPart01 = 0.5f;
        public const float DeathFloorL1 = 0.5f;
        public const float DeathFloorL100 = 1.0f;
        public const float DeathFloorClampMargin = 1f;
        public const float CriticalHeadMultiplier = 2f;
        public const float CriticalKillMultiplier = 2f;
        public const float CriticalKillCap = 0.5f;
        public const float ZombieHeadMultiplier = 1.5f;
        public const float SideSplit = 0.5f;
        public const float LimbStunShare = 0.5f;
        public const float SecondsSinceWakeCap = 1e6f;
        public const float InitialSecondsSinceWake = float.MaxValue / 2f;
        public const float MinKoSecondsLeft = 0.01f;

        public const float LegMoveBase = 0.8f;
        public const float LegMoveScale = 0.2f;
        public const float OneCrippledLegMove = 0.4f;
        public const float NoLegsMove = 0.15f;
        public const float ArmFactorBase = 0.8f;
        public const float ArmFactorScale = 0.2f;
        public const float GunConeArmScale = 0.25f;
        public const float HeadFactorBase = 0.85f;
        public const float HeadFactorScale = 0.15f;
        public const float TorsoStaminaBase = 0.7f;
        public const float TorsoStaminaScale = 0.3f;
        public const float OffHandBase = 0.7f;

        public const float TreatSecondsL1 = 12f;
        public const float TreatSecondsL100 = 4f;
        public const float StoppedFractionL1 = 0.6f;
        public const float StoppedFractionL100 = 1.0f;

        // Swing-table group weights (percent), by HitStyle.
        public const float OverheadHead = 25f;
        public const float OverheadTorso = 45f;
        public const float OverheadArm = 30f;
        public const float OverheadLeg = 0f;

        public const float HorizontalHead = 10f;
        public const float HorizontalTorso = 45f;
        public const float HorizontalArm = 35f;
        public const float HorizontalLeg = 10f;

        public const float ThrustHead = 10f;
        public const float ThrustTorso = 60f;
        public const float ThrustArm = 15f;
        public const float ThrustLeg = 15f;

        public const float LowSweepHead = 0f;
        public const float LowSweepTorso = 20f;
        public const float LowSweepArm = 10f;
        public const float LowSweepLeg = 70f;

        public const float ZombieSwipeHead = 10f;
        public const float ZombieSwipeTorso = 40f;
        public const float ZombieSwipeArm = 35f;
        public const float ZombieSwipeLeg = 15f;

        public const float ZombieBiteHead = 10f;
        public const float ZombieBiteTorso = 40f;
        public const float ZombieBiteArm = 50f;
        public const float ZombieBiteLeg = 0f;

        public const float AnimalBiteHead = 0f;
        public const float AnimalBiteTorso = 20f;
        public const float AnimalBiteArm = 30f;
        public const float AnimalBiteLeg = 50f;

        public const float DownedHead = 25f;
        public const float DownedTorso = 55f;
        public const float DownedArm = 10f;
        public const float DownedLeg = 10f;

        public const float SkillAimPerPoint = 0.5f;
        public const float HeadPointHeight = 0.86f;
        public const float TorsoPointHeight = 0.50f;
        public const float ArmPointLateral = 0.55f;
        public const float LegPointLateral = 0.15f;
        public const float ExplosiveTorsoShare = 0.40f;
        public const float ExplosiveOtherShare = 0.12f;

        public static readonly float Ln2 = (float)Math.Log(2.0);
    }
}
