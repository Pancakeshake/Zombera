// ElevationCombatRuntimeBridge.cs — Unity runtime bridge into Zombera.Sim ElevationCombatRules
// for prone 0.28m muzzle clearance / accuracy bonus and rooftop downward parapet overwatch.
using UnityEngine;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.Combat
{
    /// <summary>Snapshot of an elevated rooftop deck and front parapet lip in Unity world space.</summary>
    public readonly struct RooftopPlatformSnapshot
    {
        public readonly float MinX;
        public readonly float MaxX;
        public readonly float MinZ;
        public readonly float MaxZ;
        public readonly float TopY;
        public readonly float ParapetHeightM;
        public readonly float ParapetEdgeZ;
        public readonly float ParapetThicknessM;

        public RooftopPlatformSnapshot(
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float topY,
            float parapetHeightM,
            float parapetEdgeZ,
            float parapetThicknessM = 0.28f)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            TopY = topY;
            ParapetHeightM = parapetHeightM;
            ParapetEdgeZ = parapetEdgeZ;
            ParapetThicknessM = parapetThicknessM;
        }

        public ArenaPlatform ToArenaPlatform(int id = 1)
        {
            return new ArenaPlatform(
                id, MinX, MaxX, MinZ, MaxZ, TopY, ParapetHeightM, ParapetEdgeZ, ParapetThicknessM);
        }
    }

    /// <summary>Snapshot of a shooter or rooftop defender's stance, elevation, and facing.</summary>
    public readonly struct ElevationShooterSnapshot
    {
        public readonly Vector3 RootPosition;
        public readonly float YawDeg;
        public readonly float ElevationY;
        public readonly CombatStance Stance;
        public readonly float SkillLevel;

        public ElevationShooterSnapshot(
            Vector3 rootPosition,
            float yawDeg,
            float elevationY,
            CombatStance stance,
            float skillLevel = 50f)
        {
            RootPosition = rootPosition;
            YawDeg = yawDeg;
            ElevationY = elevationY;
            Stance = stance;
            SkillLevel = skillLevel;
        }
    }

    public readonly struct ProneShotEvaluation
    {
        public readonly bool ClearsGround;
        public readonly float MuzzleClearanceM;
        public readonly float HurtboxHeightM;
        public readonly float DispersionRad;
        public readonly float StandingDispersionRad;
        public readonly float FireIntervalScale;
        public readonly Vector3 MuzzleWorld;

        public ProneShotEvaluation(
            bool clearsGround,
            float muzzleClearanceM,
            float hurtboxHeightM,
            float dispersionRad,
            float standingDispersionRad,
            float fireIntervalScale,
            Vector3 muzzleWorld)
        {
            ClearsGround = clearsGround;
            MuzzleClearanceM = muzzleClearanceM;
            HurtboxHeightM = hurtboxHeightM;
            DispersionRad = dispersionRad;
            StandingDispersionRad = standingDispersionRad;
            FireIntervalScale = fireIntervalScale;
            MuzzleWorld = muzzleWorld;
        }
    }

    public readonly struct RooftopShotEvaluation
    {
        public readonly bool ClearsParapet;
        public readonly float MuzzleClearanceAboveParapetM;
        public readonly float AimPitchDeg;
        public readonly float FlightTimeSec;
        public readonly Vector3 MuzzleWorld;
        public readonly Vector3 AimTargetWorld;
        public readonly Vector3 ProjectileWorldVelocity;

        public RooftopShotEvaluation(
            bool clearsParapet,
            float muzzleClearanceAboveParapetM,
            float aimPitchDeg,
            float flightTimeSec,
            Vector3 muzzleWorld,
            Vector3 aimTargetWorld,
            Vector3 projectileWorldVelocity)
        {
            ClearsParapet = clearsParapet;
            MuzzleClearanceAboveParapetM = muzzleClearanceAboveParapetM;
            AimPitchDeg = aimPitchDeg;
            FlightTimeSec = flightTimeSec;
            MuzzleWorld = muzzleWorld;
            AimTargetWorld = aimTargetWorld;
            ProjectileWorldVelocity = projectileWorldVelocity;
        }
    }

    public readonly struct RooftopPolearmEvaluation
    {
        public readonly bool ClearsParapet;
        public readonly bool HitTarget;
        public readonly BodyZone HitZone;
        public readonly float PitchDeg;
        public readonly Vector3 BaseWorld;
        public readonly Vector3 TipWorld;
        public readonly Vector3 ContactPointWorld;

        public RooftopPolearmEvaluation(
            bool clearsParapet,
            bool hitTarget,
            BodyZone hitZone,
            float pitchDeg,
            Vector3 baseWorld,
            Vector3 tipWorld,
            Vector3 contactPointWorld)
        {
            ClearsParapet = clearsParapet;
            HitTarget = hitTarget;
            HitZone = hitZone;
            PitchDeg = pitchDeg;
            BaseWorld = baseWorld;
            TipWorld = tipWorld;
            ContactPointWorld = contactPointWorld;
        }
    }

    /// <summary>
    ///     Stateless Unity runtime bridge delegating prone 0.28 m muzzle ground-clearance, tight prone
    ///     dispersion/recoil bonuses, and steep rooftop downward parapet-clearance ballistics &amp; polearm
    ///     overwatch directly to <see cref="ElevationCombatRules"/>.
    /// </summary>
    public static class ElevationCombatRuntimeBridge
    {
        public static bool EvaluateProneShot(
            Vector3 shooterRootPos,
            float yawDeg,
            float groundY,
            float skillLevel,
            Vector3 targetAimWorld,
            out ProneShotEvaluation evaluation)
        {
            var simShooter = new ArenaFighterState
            {
                Pos = new SimVec3(shooterRootPos.x, groundY, shooterRootPos.z),
                YawDeg = yawDeg,
                ElevationY = groundY,
                Stance = CombatStance.Prone
            };
            var emptyPlatform = default(ArenaPlatform);
            var muzzleW = ElevationCombatRules.ComputeMuzzleWorld(simShooter, false, in emptyPlatform, out var clearanceM);
            var clipsGround = ElevationCombatRules.TestShotClipsGround(muzzleW, ToSimVec3(targetAimWorld), groundY);
            var proneDisp = ElevationCombatRules.ComputeDispersionRad(CombatStance.Prone, skillLevel);
            var standDisp = ElevationCombatRules.ComputeDispersionRad(CombatStance.Standing, skillLevel);
            var fireScale = ElevationCombatRules.ComputeFireIntervalScale(CombatStance.Prone);
            var hurtboxH = ElevationCombatRules.GetHurtboxHeightM(CombatStance.Prone);

            evaluation = new ProneShotEvaluation(
                !clipsGround, clearanceM, hurtboxH, proneDisp, standDisp, fireScale, FromSimVec3(muzzleW));
            return !clipsGround;
        }

        public static bool EvaluateRooftopRangedOverwatch(
            in ElevationShooterSnapshot shooter,
            in RooftopPlatformSnapshot platform,
            Vector3 targetRootPos,
            float launchSpeedMps,
            bool isGrenade,
            out RooftopShotEvaluation evaluation)
        {
            var arenaPlatform = platform.ToArenaPlatform();
            var simShooter = BuildSimShooter(in shooter);
            var simTarget = new ArenaFighterState { Pos = ToSimVec3(targetRootPos) };

            var muzzleW = ElevationCombatRules.ComputeMuzzleWorld(simShooter, true, in arenaPlatform, out var clearanceM);
            var aimTargetW = ElevationCombatRules.ComputeAimTargetPoint(muzzleW, simTarget, true);
            var pitchRad = ElevationCombatRules.ComputeAimPitchRad(muzzleW, aimTargetW);
            var clipsParapet = clearanceM <= 0f || ElevationCombatRules.TestShotClipsParapet(muzzleW, aimTargetW, in arenaPlatform);

            ElevationCombatRules.SolveElevatedBallisticVelocity(
                muzzleW, aimTargetW, launchSpeedMps, isGrenade, out var worldVel, out var flightSec);

            evaluation = new RooftopShotEvaluation(
                !clipsParapet,
                clearanceM,
                pitchRad * Mathf.Rad2Deg,
                flightSec,
                FromSimVec3(muzzleW),
                FromSimVec3(aimTargetW),
                FromSimVec3(worldVel));
            return !clipsParapet;
        }

        public static bool EvaluateRooftopDownwardPolearm(
            in ElevationShooterSnapshot shooter,
            in RooftopPlatformSnapshot platform,
            Vector3 targetRootPos,
            float targetYawDeg,
            bool targetDown,
            float releaseFrac01,
            out RooftopPolearmEvaluation evaluation)
        {
            var arenaPlatform = platform.ToArenaPlatform();
            var simShooter = BuildSimShooter(in shooter);
            var targetCenter = new SimVec3(targetRootPos.x, targetRootPos.y + 1.10f, targetRootPos.z);

            ElevationCombatRules.ComputeDownwardPolearmSegment(
                simShooter, in arenaPlatform, targetCenter, releaseFrac01,
                out var baseW, out var tipW, out var pitchRad);
            var clipsParapet = ElevationCombatRules.TestShotClipsParapet(baseW, tipW, in arenaPlatform);

            var hitTarget = false;
            var hitZone = BodyZone.None;
            var contactPt = Vector3.zero;
            if (!clipsParapet)
            {
                var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                    baseW, tipW, baseW, tipW, false,
                    ToSimVec3(targetRootPos), targetDown, targetYawDeg);
                if (contact.Hit)
                {
                    hitTarget = true;
                    hitZone = contact.Zone;
                    contactPt = FromSimVec3(contact.ContactPoint);
                }
            }

            evaluation = new RooftopPolearmEvaluation(
                !clipsParapet,
                hitTarget,
                hitZone,
                pitchRad * Mathf.Rad2Deg,
                FromSimVec3(baseW),
                FromSimVec3(tipW),
                contactPt);
            return hitTarget;
        }

        private static ArenaFighterState BuildSimShooter(in ElevationShooterSnapshot s)
        {
            return new ArenaFighterState
            {
                Pos = ToSimVec3(s.RootPosition),
                YawDeg = s.YawDeg,
                ElevationY = s.ElevationY,
                Stance = s.Stance,
                SkillLevel = s.SkillLevel
            };
        }

        private static SimVec3 ToSimVec3(Vector3 v) => new SimVec3(v.x, v.y, v.z);
        private static Vector3 FromSimVec3(SimVec3 v) => new Vector3(v.x, v.y, v.z);
    }
}
