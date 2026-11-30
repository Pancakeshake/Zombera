// MountedCombatRuntimeBridge.cs — Unity runtime bridge into Zombera.Sim MountedCombatRules
// for Horseback, Motorcycle, and Car Passenger couched lancing, window lean-out melee, and drive-by fire.
using UnityEngine;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.Combat
{
    /// <summary>Snapshot of a mounted carrier (horse, motorcycle, or vehicle chassis) in Unity world space.</summary>
    public readonly struct MountedCarrierSnapshot
    {
        public readonly MountKind Kind;
        public readonly Vector3 Position;
        public readonly Vector3 Velocity;
        public readonly float SpeedMps;
        public readonly float HeadingRad;
        public readonly float HalfWidth;
        public readonly float HalfLength;
        public readonly float CabinMinY;
        public readonly float CabinMaxY;

        public MountedCarrierSnapshot(
            MountKind kind,
            Vector3 position,
            Vector3 velocity,
            float headingRad,
            float halfWidth,
            float halfLength,
            float cabinMinY,
            float cabinMaxY)
        {
            Kind = kind;
            Position = position;
            Velocity = velocity;
            SpeedMps = new Vector2(velocity.x, velocity.z).magnitude;
            HeadingRad = headingRad;
            HalfWidth = halfWidth;
            HalfLength = halfLength;
            CabinMinY = cabinMinY;
            CabinMaxY = cabinMaxY;
        }

        public static MountedCarrierSnapshot FromTransform(
            MountKind kind,
            Transform carrierTransform,
            Vector3 worldVelocity,
            float halfWidth,
            float halfLength,
            float cabinMinY,
            float cabinMaxY)
        {
            var pos = carrierTransform != null ? carrierTransform.position : Vector3.zero;
            var fwd = carrierTransform != null ? carrierTransform.forward : Vector3.forward;
            var heading = Mathf.Atan2(fwd.x, fwd.z);
            return new MountedCarrierSnapshot(kind, pos, worldVelocity, heading, halfWidth, halfLength, cabinMinY, cabinMaxY);
        }
    }

    /// <summary>Snapshot of a rider/passenger weapon mount state relative to their carrier.</summary>
    public readonly struct MountedRiderSnapshot
    {
        public readonly MountKind MountKind;
        public readonly MountedAttackMode AttackMode;
        public readonly CombatWeaponKind Weapon;
        public readonly Vector3 SeatLocalOffset;
        public readonly float LeanOutRatio;
        public readonly float LanceCooldownUntil;
        public readonly bool IsAlive;

        public MountedRiderSnapshot(
            MountKind mountKind,
            MountedAttackMode attackMode,
            CombatWeaponKind weapon,
            Vector3 seatLocalOffset,
            float leanOutRatio = 0f,
            float lanceCooldownUntil = 0f,
            bool isAlive = true)
        {
            MountKind = mountKind;
            AttackMode = attackMode;
            Weapon = weapon;
            SeatLocalOffset = seatLocalOffset;
            LeanOutRatio = Mathf.Clamp01(leanOutRatio);
            LanceCooldownUntil = lanceCooldownUntil;
            IsAlive = isAlive;
        }
    }

    public readonly struct CouchedLanceEvaluation
    {
        public readonly bool CanCouch;
        public readonly bool ClipsCabin;
        public readonly bool HitTarget;
        public readonly BodyZone HitZone;
        public readonly float RelativeClosingSpeedMps;
        public readonly float FinalDamage;
        public readonly Vector3 LanceBaseWorld;
        public readonly Vector3 LanceTipWorld;
        public readonly Vector3 ContactPointWorld;

        public CouchedLanceEvaluation(
            bool canCouch,
            bool clipsCabin,
            bool hitTarget,
            BodyZone hitZone,
            float relativeClosingSpeedMps,
            float finalDamage,
            Vector3 lanceBaseWorld,
            Vector3 lanceTipWorld,
            Vector3 contactPointWorld)
        {
            CanCouch = canCouch;
            ClipsCabin = clipsCabin;
            HitTarget = hitTarget;
            HitZone = hitZone;
            RelativeClosingSpeedMps = relativeClosingSpeedMps;
            FinalDamage = finalDamage;
            LanceBaseWorld = lanceBaseWorld;
            LanceTipWorld = lanceTipWorld;
            ContactPointWorld = contactPointWorld;
        }
    }

    public readonly struct WindowMeleeEvaluation
    {
        public readonly bool ClipsCabin;
        public readonly bool HitTarget;
        public readonly BodyZone HitZone;
        public readonly float SpeedDamageMultiplier;
        public readonly float FinalDamage;
        public readonly Vector3 BladeBaseWorld;
        public readonly Vector3 BladeTipWorld;
        public readonly Vector3 ContactPointWorld;

        public WindowMeleeEvaluation(
            bool clipsCabin,
            bool hitTarget,
            BodyZone hitZone,
            float speedDamageMultiplier,
            float finalDamage,
            Vector3 bladeBaseWorld,
            Vector3 bladeTipWorld,
            Vector3 contactPointWorld)
        {
            ClipsCabin = clipsCabin;
            HitTarget = hitTarget;
            HitZone = hitZone;
            SpeedDamageMultiplier = speedDamageMultiplier;
            FinalDamage = finalDamage;
            BladeBaseWorld = bladeBaseWorld;
            BladeTipWorld = bladeTipWorld;
            ContactPointWorld = contactPointWorld;
        }
    }

    public readonly struct DriveByShotEvaluation
    {
        public readonly bool InFiringArc;
        public readonly bool ClipsCabin;
        public readonly Vector3 MuzzleWorld;
        public readonly Vector3 LeadAimDirection;
        public readonly Vector3 ProjectileWorldVelocity;

        public DriveByShotEvaluation(
            bool inFiringArc,
            bool clipsCabin,
            Vector3 muzzleWorld,
            Vector3 leadAimDirection,
            Vector3 projectileWorldVelocity)
        {
            InFiringArc = inFiringArc;
            ClipsCabin = clipsCabin;
            MuzzleWorld = muzzleWorld;
            LeadAimDirection = leadAimDirection;
            ProjectileWorldVelocity = projectileWorldVelocity;
        }
    }

    /// <summary>
    ///     Stateless Unity runtime bridge delegating mounted couched lancing, car-window lean-out sword melee,
    ///     and passenger bow/gun drive-by ballistics directly to <see cref="MountedCombatRules"/>.
    /// </summary>
    public static class MountedCombatRuntimeBridge
    {
        public static bool EvaluateCouchedLance(
            in MountedRiderSnapshot rider,
            in MountedCarrierSnapshot carrier,
            Vector3 targetRootPos,
            float targetYawDeg,
            bool targetDown,
            Vector3 targetVelocity,
            float baseLanceDamage,
            float nowSeconds,
            out CouchedLanceEvaluation evaluation)
        {
            var simCarrier = BuildCarrierState(in carrier);
            var simRider = BuildRiderState(in rider, simCarrier);
            var canCouch = MountedCombatRules.CanCouchLance(simRider, nowSeconds);
            MountedCombatRules.ComputeCouchedLanceSegment(simRider, simCarrier, out var baseW, out var tipW);
            var clipsCabin = MountedCombatRules.TestSegmentIntersectsCarrierCabin(baseW, tipW, simCarrier);

            var relVel = carrier.Velocity - targetVelocity;
            var closingSpeed = Mathf.Max(0f, new Vector2(relVel.x, relVel.z).magnitude);
            var finalDamage = 0f;
            var hitTarget = false;
            var hitZone = BodyZone.None;
            var contactPt = Vector3.zero;

            if (canCouch && !clipsCabin)
            {
                var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                    baseW, tipW, baseW, tipW, false,
                    ToSimVec3(targetRootPos), targetDown, targetYawDeg);
                if (contact.Hit)
                {
                    hitTarget = true;
                    hitZone = contact.Zone;
                    contactPt = FromSimVec3(contact.ContactPoint);
                    finalDamage = MountedCombatRules.ComputeCouchedLanceDamage(baseLanceDamage, closingSpeed)
                                  * BodyZoneContact.ZoneDamageMultiplier(contact.Zone);
                }
            }

            evaluation = new CouchedLanceEvaluation(
                canCouch, clipsCabin, hitTarget, hitZone, closingSpeed, finalDamage,
                FromSimVec3(baseW), FromSimVec3(tipW), contactPt);
            return hitTarget;
        }

        public static bool EvaluateWindowLeanMelee(
            in MountedRiderSnapshot rider,
            in MountedCarrierSnapshot carrier,
            float releaseProgress01,
            Vector3 prevBaseWorld,
            Vector3 prevTipWorld,
            bool hasPrev,
            Vector3 targetRootPos,
            float targetYawDeg,
            bool targetDown,
            float baseMeleeDamage,
            out WindowMeleeEvaluation evaluation)
        {
            var simCarrier = BuildCarrierState(in carrier);
            var simRider = BuildRiderState(in rider, simCarrier);
            MountedCombatRules.ComputeWindowLeanBladeSegment(
                simRider, simCarrier, releaseProgress01, out var baseW, out var tipW);
            var clipsCabin = MountedCombatRules.TestSegmentIntersectsCarrierCabin(baseW, tipW, simCarrier);
            var speedMult = MountedCombatRules.ComputeWindowMeleeSpeedMultiplier(carrier.SpeedMps);

            var hitTarget = false;
            var hitZone = BodyZone.None;
            var contactPt = Vector3.zero;
            var finalDamage = 0f;

            if (!clipsCabin)
            {
                var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                    ToSimVec3(prevBaseWorld), ToSimVec3(prevTipWorld), baseW, tipW, hasPrev,
                    ToSimVec3(targetRootPos), targetDown, targetYawDeg);
                if (contact.Hit)
                {
                    hitTarget = true;
                    hitZone = contact.Zone;
                    contactPt = FromSimVec3(contact.ContactPoint);
                    finalDamage = baseMeleeDamage * speedMult * BodyZoneContact.ZoneDamageMultiplier(contact.Zone);
                }
            }

            evaluation = new WindowMeleeEvaluation(
                clipsCabin, hitTarget, hitZone, speedMult, finalDamage,
                FromSimVec3(baseW), FromSimVec3(tipW), contactPt);
            return hitTarget;
        }

        public static bool EvaluatePassengerDriveByShot(
            in MountedRiderSnapshot rider,
            in MountedCarrierSnapshot carrier,
            Vector3 targetAimWorld,
            float muzzleSpeedMps,
            bool applyGravity,
            out DriveByShotEvaluation evaluation)
        {
            var simCarrier = BuildCarrierState(in carrier);
            var simRider = BuildRiderState(in rider, simCarrier);
            var simTarget = ToSimVec3(targetAimWorld);

            var inArc = MountedCombatRules.IsTargetInPassengerFiringArc(simRider, simCarrier, simTarget);
            var muzzleW = MountedCombatRules.ComputePassengerMuzzleWorld(simRider, simCarrier);
            MountedCombatRules.SolveDriveByProjectileVelocity(
                muzzleW, simTarget, simCarrier.Vel, muzzleSpeedMps, applyGravity,
                out var worldVel, out var aimDir);

            var clearanceProbeEnd = muzzleW + aimDir * 1.4f;
            var clipsCabin = MountedCombatRules.TestSegmentIntersectsCarrierCabin(muzzleW, clearanceProbeEnd, simCarrier);

            evaluation = new DriveByShotEvaluation(
                inArc, clipsCabin, FromSimVec3(muzzleW), FromSimVec3(aimDir), FromSimVec3(worldVel));
            return inArc && !clipsCabin;
        }

        private static MountedCarrierState BuildCarrierState(in MountedCarrierSnapshot s)
        {
            return new MountedCarrierState
            {
                CarrierKind = s.Kind,
                Pos = ToSimVec3(s.Position),
                Vel = ToSimVec3(s.Velocity),
                SpeedMps = s.SpeedMps,
                HeadingRad = s.HeadingRad,
                HalfWidth = s.HalfWidth,
                HalfLength = s.HalfLength,
                CabinMinY = s.CabinMinY,
                CabinMaxY = s.CabinMaxY
            };
        }

        private static ArenaFighterState BuildRiderState(in MountedRiderSnapshot r, MountedCarrierState carrier)
        {
            var f = new ArenaFighterState
            {
                Hp = r.IsAlive ? 100f : 0f,
                MaxHp = 100f,
                Phase = r.IsAlive ? MeleePhase.Ready : MeleePhase.Dead,
                MountKind = r.MountKind,
                MountedAttackMode = r.AttackMode,
                Weapon = r.Weapon,
                SeatLocalX = r.SeatLocalOffset.x,
                SeatLocalY = r.SeatLocalOffset.y,
                SeatLocalZ = r.SeatLocalOffset.z,
                LeanOutRatio = r.LeanOutRatio,
                LanceCooldownUntil = r.LanceCooldownUntil
            };
            MountedCombatRules.SyncMountedFighterTransform(f, carrier);
            return f;
        }

        private static SimVec3 ToSimVec3(Vector3 v) => new SimVec3(v.x, v.y, v.z);
        private static Vector3 FromSimVec3(SimVec3 v) => new Vector3(v.x, v.y, v.z);
    }
}
