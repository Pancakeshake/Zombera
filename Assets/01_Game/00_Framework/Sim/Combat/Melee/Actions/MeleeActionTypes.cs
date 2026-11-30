// MeleeActionTypes.cs — Pure C# enums, weapon combat catalog, events, and arena geometry types.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using Zombera.Core;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    public enum MeleePhase
    {
        Ready = 0,
        Windup = 1,
        Release = 2,
        Recovery = 3,
        Guard = 4,
        Parry = 5,
        GuardBroken = 6,
        StaggerLight = 7,
        StaggerHeavy = 8,
        Down = 9,
        GettingUp = 10,
        Grabbed = 11,
        Grabbing = 12,
        Dodge = 13,
        Aiming = 14,
        Firing = 15,
        Reloading = 16,
        Throwing = 17,
        Dead = 18
    }

    public enum SwingDirection
    {
        None = 0,
        Left = 1,
        Right = 2,
        Overhead = 3,
        Thrust = 4,
        Low = 5,
        Sweep = 6
    }

    public enum BodyZone
    {
        None = 0,
        Legs = 1,
        Torso = 2,
        Head = 3
    }

    public enum CombatWeaponKind
    {
        Unarmed = 0,
        Katana = 1,
        Sword1H = 2,
        SwordAndShield = 3,
        FireAxe2H = 4,
        Sledgehammer2H = 5,
        Polearm = 6,
        Bow = 7,
        Pistol = 8,
        Rifle = 9,
        AssaultRifle = 10,
        Grenade = 11,
        ZombieClaw = 12,
        ZombieLunge = 13
    }

    public enum CombatFaction
    {
        Survivor = 0,
        Zombie = 1,
        HostileHuman = 2
    }

    public enum FormationRole
    {
        None = 0,
        FrontLine = 1,
        SecondRank = 2,
        CircleFlank = 3,
        WedgeWing = 4
    }

    public enum FormationTacticalMode
    {
        None = 0,
        HoldSlot = 1,
        AdvanceSlot = 2,
        Flanking = 3,
        Pursuing = 4
    }

    public enum CombatEventKind
    {
        WindupStart = 0,
        ReleaseStart = 1,
        TraceHit = 2,
        TraceGraze = 3,
        Blocked = 4,
        Parried = 5,
        GuardBroken = 6,
        WallBounce = 7,
        StaggerLight = 8,
        StaggerHeavy = 9,
        Knockdown = 10,
        GrabStart = 11,
        GrabBreakFree = 12,
        GrabRescue = 13,
        GrabBite = 14,
        Dodge = 15,
        Feint = 16,
        ProjectileFired = 17,
        ProjectileHit = 18,
        GrenadeBlast = 19,
        Death = 20
    }

    /// <summary>Adapter exposing DeterministicRng as IRandomSource for MeleeAccuracyModel.</summary>
    public readonly struct DeterministicRngAdapter : IRandomSource
    {
        private readonly DeterministicRng _rng;

        public DeterministicRngAdapter(DeterministicRng rng)
        {
            _rng = rng;
        }

        public float NextFloat01()
        {
            return _rng.NextFloat();
        }
    }

    /// <summary>Solid wall box in the combat arena used for movement blocking and blade wall-bounce.</summary>
    public readonly struct ArenaWall
    {
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;
        public readonly float HeightY;

        public ArenaWall(float minX, float minZ, float maxX, float maxZ, float heightY = 2.6f)
        {
            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
            HeightY = heightY;
        }
    }

    /// <summary>Live arrow, bullet, or thrown grenade simulated inside CombatArenaSim.</summary>
    public sealed class ArenaProjectile
    {
        public int Id;
        public int OwnerId;
        public CombatFaction OwnerFaction;
        public CombatWeaponKind WeaponKind;
        public SimVec3 Pos;
        public SimVec3 PrevPos;
        public SimVec3 Vel;
        public float Damage;
        public float BlastRadius;
        public float FuseTimer;
        public float LifeRemaining;
        public bool IsGrenade;
        public bool ApplyGravity;
        public bool FromMountedDriveBy;
        public bool FromProneMarksman;
        public bool FromRooftopDownward;
        public bool Alive;
    }

    /// <summary>One timestamped combat telemetry event emitted by the pure simulation.</summary>
    public readonly struct CombatTraceEvent
    {
        public readonly long Tick;
        public readonly float TimeSec;
        public readonly CombatEventKind Kind;
        public readonly int AttackerId;
        public readonly int DefenderId;
        public readonly BodyZone Zone;
        public readonly SwingDirection Direction;
        public readonly float Damage;
        public readonly float ContactX;
        public readonly float ContactY;
        public readonly float ContactZ;
        public readonly float BladeToCapsuleDistM;
        public readonly string ClipName;
        public readonly float ClipNormTime;

        public CombatTraceEvent(
            long tick,
            float timeSec,
            CombatEventKind kind,
            int attackerId,
            int defenderId,
            BodyZone zone,
            SwingDirection direction,
            float damage,
            SimVec3 contact,
            float bladeToCapsuleDistM,
            string clipName,
            float clipNormTime)
        {
            Tick = tick;
            TimeSec = timeSec;
            Kind = kind;
            AttackerId = attackerId;
            DefenderId = defenderId;
            Zone = zone;
            Direction = direction;
            Damage = damage;
            ContactX = contact.x;
            ContactY = contact.y;
            ContactZ = contact.z;
            BladeToCapsuleDistM = bladeToCapsuleDistM;
            ClipName = clipName ?? string.Empty;
            ClipNormTime = clipNormTime;
        }
    }

    /// <summary>Immutable per-weapon combat parameters and preferred animation clip IDs.</summary>
    public readonly struct WeaponCombatSpec
    {
        public readonly CombatWeaponKind Kind;
        public readonly MeleeClass MeleeClass;
        public readonly float ReachM;
        public readonly float BladeLengthM;
        public readonly float WindupSec;
        public readonly float ReleaseSec;
        public readonly float RecoverySec;
        public readonly float Damage;
        public readonly float StaggerPower;
        public readonly int CleaveCount;
        public readonly float SecondaryCleaveScale;
        public readonly float StaminaCost;
        public readonly bool IsHeavy;
        public readonly bool CrushThrough;
        public readonly bool IsRanged;
        public readonly float RangeM;
        public readonly float ProjectileSpeed;
        public readonly float BlastRadius;
        public readonly int MagSize;
        public readonly float ReloadSec;
        public readonly float FireIntervalSec;
        public readonly bool CanBlock;
        public readonly bool HasShield;
        public readonly string IdleClip;
        public readonly string[] AttackClips;
        public readonly string RecoveryClip;
        public readonly string BlockClip;
        public readonly string ParryClip;
        public readonly string ReloadClip;
        public readonly string AimClip;

        public WeaponCombatSpec(
            CombatWeaponKind kind,
            MeleeClass meleeClass,
            float reachM,
            float bladeLengthM,
            float windupSec,
            float releaseSec,
            float recoverySec,
            float damage,
            float staggerPower,
            int cleaveCount,
            float secondaryCleaveScale,
            float staminaCost,
            bool isHeavy,
            bool crushThrough,
            bool isRanged,
            float rangeM,
            float projectileSpeed,
            float blastRadius,
            int magSize,
            float reloadSec,
            float fireIntervalSec,
            bool canBlock,
            bool hasShield,
            string idleClip,
            string[] attackClips,
            string recoveryClip,
            string blockClip,
            string parryClip,
            string reloadClip,
            string aimClip)
        {
            Kind = kind;
            MeleeClass = meleeClass;
            ReachM = reachM;
            BladeLengthM = bladeLengthM;
            WindupSec = windupSec;
            ReleaseSec = releaseSec;
            RecoverySec = recoverySec;
            Damage = damage;
            StaggerPower = staggerPower;
            CleaveCount = cleaveCount;
            SecondaryCleaveScale = secondaryCleaveScale;
            StaminaCost = staminaCost;
            IsHeavy = isHeavy;
            CrushThrough = crushThrough;
            IsRanged = isRanged;
            RangeM = rangeM;
            ProjectileSpeed = projectileSpeed;
            BlastRadius = blastRadius;
            MagSize = magSize;
            ReloadSec = reloadSec;
            FireIntervalSec = fireIntervalSec;
            CanBlock = canBlock;
            HasShield = hasShield;
            IdleClip = idleClip;
            AttackClips = attackClips;
            RecoveryClip = recoveryClip;
            BlockClip = blockClip;
            ParryClip = parryClip;
            ReloadClip = reloadClip;
            AimClip = aimClip;
        }
    }

    /// <summary>Static zero-allocation catalog of all combat weapon specs.</summary>
    public static class WeaponCombatCatalog
    {
        private static readonly WeaponCombatSpec UnarmedSpec = new WeaponCombatSpec(
            CombatWeaponKind.Unarmed, MeleeClass.Unarmed, 1.25f, 0.35f,
            0.22f, 0.16f, 0.24f, 9f, 16f, 1, 0.6f, 5f, false, false,
            false, 1.25f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_Combat_Idle", new[] { "KI_Punch_R1", "KI_Punch_L1", "KI_Kick_R1" },
            "KI_Combat_Idle", "KI_1H_Parry_Loop", "KI_1H_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec KatanaSpec = new WeaponCombatSpec(
            CombatWeaponKind.Katana, MeleeClass.Blade, 1.72f, 1.05f,
            0.24f, 0.22f, 0.26f, 19f, 27f, 3, 0.72f, 7f, false, false,
            false, 1.72f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_2H_Idle",
            new[] { "UAL_Sword_Light_A", "UAL_Sword_Light_B", "UAL_Sword_Regular_A", "UAL_Sword_Regular_B", "UAL_Sword_Heavy_A", "UAL_Sword_Heavy_B" },
            "UAL_Sword_Light_A_Rec", "UAL_Sword_Block", "KI_2H_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec Sword1HSpec = new WeaponCombatSpec(
            CombatWeaponKind.Sword1H, MeleeClass.Blade, 1.62f, 0.95f,
            0.25f, 0.22f, 0.27f, 18f, 24f, 2, 0.65f, 7f, false, false,
            false, 1.62f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_1H_Idle",
            new[] { "KI_1H_Slash_R1", "KI_1H_Slash_R2", "KI_1H_Slash_R3", "KI_1H_Slash_R4" },
            "UAL_Sword_Light_A_Rec", "KI_1H_Parry_Loop", "KI_1H_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec SwordAndShieldSpec = new WeaponCombatSpec(
            CombatWeaponKind.SwordAndShield, MeleeClass.Blade, 1.58f, 0.92f,
            0.26f, 0.22f, 0.26f, 17f, 26f, 2, 0.62f, 7f, false, false,
            false, 1.58f, 0f, 0f, 0, 0f, 0f, true, true,
            "KI_1H_Idle",
            new[] { "KI_1H_Slash_R1", "KI_1H_Slash_R2", "KI_1H_Slash_R3", "KI_Shield_Bash_1" },
            "UAL_Sword_Light_A_Rec", "KI_Shield_Block_Loop", "KI_Shield_Block_Hit", "", "");

        private static readonly WeaponCombatSpec FireAxe2HSpec = new WeaponCombatSpec(
            CombatWeaponKind.FireAxe2H, MeleeClass.Blade, 1.82f, 1.08f,
            0.38f, 0.24f, 0.38f, 28f, 50f, 3, 0.70f, 12f, true, true,
            false, 1.82f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_2H_Idle", new[] { "KI_2H_Swing_1", "KI_2H_Swing_2" },
            "UAL_Sword_Heavy_A_Rec", "KI_2H_Parry_Loop", "KI_2H_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec Sledgehammer2HSpec = new WeaponCombatSpec(
            CombatWeaponKind.Sledgehammer2H, MeleeClass.Blunt, 1.76f, 1.05f,
            0.44f, 0.26f, 0.44f, 32f, 68f, 2, 0.65f, 14f, true, true,
            false, 1.76f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_2H_Idle", new[] { "KI_2H_Swing_2", "KI_2H_Swing_1" },
            "UAL_Sword_Heavy_A_Rec", "KI_2H_Parry_Loop", "KI_2H_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec PolearmSpec = new WeaponCombatSpec(
            CombatWeaponKind.Polearm, MeleeClass.Lance, 2.25f, 1.60f,
            0.30f, 0.24f, 0.34f, 22f, 36f, 2, 0.60f, 10f, false, false,
            false, 2.25f, 0f, 0f, 0, 0f, 0f, true, false,
            "KI_Pole_Idle", new[] { "KI_Pole_Attack_1" },
            "KI_Pole_Parry_Hit", "KI_Pole_Parry_Loop", "KI_Pole_Parry_Hit", "", "");

        private static readonly WeaponCombatSpec BowSpec = new WeaponCombatSpec(
            CombatWeaponKind.Bow, MeleeClass.Improvised, 1.30f, 0.55f,
            0.45f, 0.16f, 0.25f, 34f, 22f, 1, 0f, 6f, false, false,
            true, 18f, 26f, 0f, 12, 0.9f, 0.95f, false, false,
            "KI_Bow_Idle", new[] { "KI_Bow_Release" },
            "KI_Bow_Idle", "KI_Bow_Idle", "KI_Bow_Idle", "KI_Bow_Load", "KI_Bow_Hold");

        private static readonly WeaponCombatSpec PistolSpec = new WeaponCombatSpec(
            CombatWeaponKind.Pistol, MeleeClass.Improvised, 1.20f, 0.35f,
            0.18f, 0.12f, 0.22f, 26f, 18f, 1, 0f, 2f, false, false,
            true, 16f, 46f, 0f, 12, 1.5f, 0.42f, false, false,
            "KI_Gun_Aim", new[] { "KI_Gun_Shoot" },
            "KI_Gun_Aim", "KI_Gun_Aim", "KI_Gun_Aim", "KI_Gun_Reload", "KI_Gun_Aim");

        private static readonly WeaponCombatSpec RifleSpec = new WeaponCombatSpec(
            CombatWeaponKind.Rifle, MeleeClass.Improvised, 1.35f, 0.65f,
            0.22f, 0.12f, 0.28f, 44f, 30f, 1, 0f, 2f, false, false,
            true, 24f, 58f, 0f, 8, 1.8f, 0.68f, false, false,
            "KI_Rifle_Aim", new[] { "KI_Rifle_Shoot" },
            "KI_Rifle_Aim", "KI_Rifle_Aim", "KI_Rifle_Aim", "KI_Rifle_Reload", "KI_Rifle_Aim");

        private static readonly WeaponCombatSpec AssaultRifleSpec = new WeaponCombatSpec(
            CombatWeaponKind.AssaultRifle, MeleeClass.Improvised, 1.35f, 0.65f,
            0.14f, 0.10f, 0.16f, 26f, 16f, 1, 0f, 1.5f, false, false,
            true, 22f, 56f, 0f, 24, 1.7f, 0.24f, false, false,
            "KI_AR_Aim", new[] { "KI_AR_Shoot" },
            "KI_AR_Aim", "KI_AR_Aim", "KI_AR_Aim", "KI_AR_Reload", "KI_AR_Aim");

        private static readonly WeaponCombatSpec GrenadeSpec = new WeaponCombatSpec(
            CombatWeaponKind.Grenade, MeleeClass.Improvised, 1.20f, 0.30f,
            0.40f, 0.18f, 0.36f, 82f, 80f, 1, 0f, 10f, true, false,
            true, 13f, 11.5f, 3.6f, 4, 1.2f, 2.8f, false, false,
            "KI_Combat_Idle", new[] { "KI_Grenade_Throw" },
            "KI_Combat_Idle", "KI_Combat_Idle", "KI_Combat_Idle", "KI_Combat_Idle", "KI_Combat_Idle");

        private static readonly WeaponCombatSpec ZombieClawSpec = new WeaponCombatSpec(
            CombatWeaponKind.ZombieClaw, MeleeClass.Unarmed, 1.30f, 0.38f,
            0.36f, 0.22f, 0.45f, 12f, 19f, 1, 0.5f, 4f, false, false,
            false, 1.30f, 0f, 0f, 0, 0f, 0f, false, false,
            "ZF_Idle", new[] { "ZF_Attack_Combo_1", "ZF_Attack_Fwd_1", "ZF_Attack_InPlace_1" },
            "ZF_Idle", "ZF_Idle", "ZF_Idle", "", "");

        private static readonly WeaponCombatSpec ZombieLungeSpec = new WeaponCombatSpec(
            CombatWeaponKind.ZombieLunge, MeleeClass.Unarmed, 1.48f, 0.42f,
            0.40f, 0.24f, 0.49f, 14f, 25f, 1, 0.5f, 6f, false, false,
            false, 1.48f, 0f, 0f, 0, 0f, 0f, false, false,
            "ZF_Idle", new[] { "ZF_Attack_Lunge_1", "ZF_Attack_Lunge_2", "ZF_Attack_Fwd_1" },
            "ZF_Idle", "ZF_Idle", "ZF_Idle", "", "");

        public static WeaponCombatSpec For(CombatWeaponKind kind)
        {
            switch (kind)
            {
                case CombatWeaponKind.Katana: return KatanaSpec;
                case CombatWeaponKind.Sword1H: return Sword1HSpec;
                case CombatWeaponKind.SwordAndShield: return SwordAndShieldSpec;
                case CombatWeaponKind.FireAxe2H: return FireAxe2HSpec;
                case CombatWeaponKind.Sledgehammer2H: return Sledgehammer2HSpec;
                case CombatWeaponKind.Polearm: return PolearmSpec;
                case CombatWeaponKind.Bow: return BowSpec;
                case CombatWeaponKind.Pistol: return PistolSpec;
                case CombatWeaponKind.Rifle: return RifleSpec;
                case CombatWeaponKind.AssaultRifle: return AssaultRifleSpec;
                case CombatWeaponKind.Grenade: return GrenadeSpec;
                case CombatWeaponKind.ZombieClaw: return ZombieClawSpec;
                case CombatWeaponKind.ZombieLunge: return ZombieLungeSpec;
                default: return UnarmedSpec;
            }
        }
    }
}
