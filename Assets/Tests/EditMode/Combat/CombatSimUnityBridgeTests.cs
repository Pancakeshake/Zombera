// CombatSimUnityBridgeTests.cs — EditMode tests verifying Track B Zombera.Sim combat rules wired into
// Unity 05_Combat runtime bridges (formations/flank/0-FF/supine, mounted, elevation, and grip grasps).
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee.Actions;
using Zombera.Editor.Combat;
using Zombera.Gameplay;

namespace Zombera.Tests.EditMode.Combat
{
    public sealed class CombatSimUnityBridgeTests
    {
        [Test]
        public void BodyZoneContact_SupineKnockdownHurtbox_MissesStandingHeadAndHitsLowHorizontalBody()
        {
            var defenderRoot = new Vector3(0f, 0f, 0f);

            // High slash at standing head height (y=1.60) misses a supine knocked-down defender.
            var highSlash = CombatEncounterManager.EvaluateSimBodyContact(
                new Vector3(-0.6f, 1.60f, 0f), new Vector3(0.6f, 1.60f, 0f),
                new Vector3(-0.6f, 1.60f, 0f), new Vector3(0.6f, 1.60f, 0f),
                false, defenderRoot, 0f, defenderDown: true, downProgress01: 1f);
            Assert.IsFalse(highSlash.Hit, "Standing-height slash must miss supine knocked-down defender");

            // Low finisher at supine torso/head height (y=0.22) hits the horizontal downed body cleanly.
            var lowSlash = CombatEncounterManager.EvaluateSimBodyContact(
                new Vector3(-0.5f, 0.22f, 0.45f), new Vector3(0.5f, 0.22f, 0.45f),
                new Vector3(-0.5f, 0.22f, 0.45f), new Vector3(0.5f, 0.22f, 0.45f),
                false, defenderRoot, 0f, defenderDown: true, downProgress01: 1f);
            Assert.IsTrue(lowSlash.Hit, "Low overhead/finisher must hit supine horizontal hurtbox");
            Assert.That(lowSlash.Zone, Is.EqualTo(BodyZone.Head).Or.EqualTo(BodyZone.Torso));
            Assert.GreaterOrEqual(lowSlash.ZoneDamageMultiplier, 1.0f);
        }

        [Test]
        public void BodyZoneContact_ShieldGuard_InterceptsBladeAtOuterShieldFace()
        {
            var defenderRoot = new Vector3(0f, 0f, 0f);
            var thrust = CombatEncounterManager.EvaluateSimBodyContact(
                new Vector3(0.10f, 0.96f, 1.40f), new Vector3(0.10f, 0.96f, 0.40f),
                new Vector3(0.10f, 0.96f, 1.40f), new Vector3(0.10f, 0.96f, 0.40f),
                false, defenderRoot, 0f, defenderDown: false, downProgress01: 0f, defenderHoldingShieldGuard: true);

            Assert.IsTrue(thrust.Hit);
            Assert.IsTrue(thrust.BlockedByShield, "Held shield guard must intercept incoming thrust at outer shield plate");
            Assert.Greater(thrust.ContactPoint.z, 0.55f, "Shield contact must occur at outer shield face ahead of torso");
        }

        [Test]
        public void FriendlyBladeGuard_BlocksInterveningAllyWhileAllowingSecondRankPolearmOverFrontShield()
        {
            var attackerPos = new Vector3(0f, 0f, -2.94f);
            var defenderPos = new Vector3(0f, 0f, -1.05f);
            var frontShieldDirect = new List<Vector3> { new(0f, 0f, -2.00f) };

            // Normal 1H blade slicing straight through an intervening ally at torso height MUST be blocked (0 FF).
            var blocked1H = CombatEncounterManager.EvaluateFriendlyBladeGuard(
                attackerPos, defenderPos,
                new Vector3(0f, 1.12f, -2.60f), new Vector3(0f, 1.12f, -1.15f),
                isSecondRankPolearm: false, frontShieldDirect);
            Assert.IsTrue(blocked1H, "Zero friendly-fire guard must block non-polearm sweep through intervening ally");

            // Second-rank polearm thrusting cleanly through the inter-shield lane (ally 0.60m lateral) is allowed.
            var frontShieldFlanking = new List<Vector3> { new(-0.60f, 0f, -2.00f), new(0.60f, 0f, -2.00f) };
            var blockedPoleLane = CombatEncounterManager.EvaluateFriendlyBladeGuard(
                attackerPos, defenderPos,
                new Vector3(0f, 1.32f, -2.60f), new Vector3(0f, 1.32f, -1.05f),
                isSecondRankPolearm: true, frontShieldFlanking);
            Assert.IsFalse(blockedPoleLane, "Second-rank polearm thrust through inter-shield lane must be permitted");

            // Second-rank polearm thrusting elevated over a crouched/shielded front ally (y=1.55m) is also allowed.
            var blockedPoleOver = CombatEncounterManager.EvaluateFriendlyBladeGuard(
                attackerPos, defenderPos,
                new Vector3(0f, 1.56f, -2.60f), new Vector3(0f, 1.54f, -1.05f),
                isSecondRankPolearm: true, frontShieldDirect);
            Assert.IsFalse(blockedPoleOver, "Elevated second-rank polearm thrust over front shield must be permitted");
        }

        [Test]
        public void FlankBonus_MultiCombatOutsideBlockArcGrantsFlankMultiplier()
        {
            var defPos = Vector3.zero;
            var defFwd = Vector3.forward;

            // 1v1 rear strike with 0 other allies engaging -> no multi-combat flank bonus.
            var mult1v1 = CombatEncounterManager.ComputeFlankDamageMultiplier(
                new Vector3(0f, 0f, -1.2f), defPos, defFwd, otherAlliesEngagingDefender: 0, out var isFlank1v1);
            Assert.IsFalse(isFlank1v1);
            Assert.AreEqual(1.0f, mult1v1, 1e-4f);

            // 2v1 frontal strike inside block arc -> no flank bonus.
            var multFront = CombatEncounterManager.ComputeFlankDamageMultiplier(
                new Vector3(0f, 0f, 1.2f), defPos, defFwd, otherAlliesEngagingDefender: 1, out var isFlankFront);
            Assert.IsFalse(isFlankFront);
            Assert.AreEqual(1.0f, multFront, 1e-4f);

            // 2v1 strike from defender's side/rear (>60 deg outside block arc) -> 1.25x flank bonus.
            var mult2v1 = CombatEncounterManager.ComputeFlankDamageMultiplier(
                new Vector3(1.1f, 0f, -0.5f), defPos, defFwd, otherAlliesEngagingDefender: 1, out var isFlank2v1);
            Assert.IsTrue(isFlank2v1);
            Assert.AreEqual(1.25f, mult2v1, 1e-4f);

            // 3v1 surround flank -> 1.38x multi-attacker flank bonus.
            var mult3v1 = CombatEncounterManager.ComputeFlankDamageMultiplier(
                new Vector3(-0.9f, 0f, -0.8f), defPos, defFwd, otherAlliesEngagingDefender: 2, out var isFlank3v1);
            Assert.IsTrue(isFlank3v1);
            Assert.AreEqual(1.38f, mult3v1, 1e-4f);
        }

        [Test]
        public void MountedBridge_CouchedLance_VelocityScaledDamageAndZeroCabinClipAcrossHorseMotoCar()
        {
            var mounts = new[]
            {
                (MountKind.Horse, 11.5f, 0.42f, 1.15f, 0.35f, 1.25f, new Vector3(0f, 0.92f, 0f)),
                (MountKind.Motorcycle, 14.5f, 0.38f, 1.05f, 0.25f, 1.05f, new Vector3(0f, 0.78f, -0.05f)),
                (MountKind.CarPassengerRight, 16.0f, 0.92f, 2.25f, 0.28f, 1.48f, new Vector3(0.46f, 0.55f, 0.25f))
            };

            const float baseDmg = 36f;
            foreach (var (kind, speed, hw, hl, cMinY, cMaxY, seat) in mounts)
            {
                var carrier = new MountedCarrierSnapshot(
                    kind, Vector3.zero, new Vector3(0f, 0f, speed), 0f, hw, hl, cMinY, cMaxY);
                var rider = new MountedRiderSnapshot(
                    kind, MountedAttackMode.CouchedLance, CombatWeaponKind.Polearm, seat, leanOutRatio: 0.6f);

                // Place target directly in the lance tip's outside-cabin strike lane.
                var targetPos = new Vector3(hw + 0.34f, 0f, seat.z + 1.80f);
                var hit = MountedCombatRuntimeBridge.EvaluateCouchedLance(
                    in rider, in carrier, targetPos, 180f, false, Vector3.zero, baseDmg, 5f, out var eval);

                Assert.IsTrue(eval.CanCouch, $"Expected CanCouch on {kind} at {speed} m/s");
                Assert.IsFalse(eval.ClipsCabin, $"Couched lance must never clip cabin on {kind}");
                Assert.IsTrue(hit, $"Expected couched lance hit on {kind}");
                Assert.Greater(eval.FinalDamage, baseDmg * 1.8f, $"Expected velocity-scaled lance damage on {kind}");
            }

            // Below minimum speed (5.5 m/s) -> cannot couch lance.
            var slowCarrier = new MountedCarrierSnapshot(
                MountKind.Horse, Vector3.zero, new Vector3(0f, 0f, 3.0f), 0f, 0.42f, 1.15f, 0.35f, 1.25f);
            var slowRider = new MountedRiderSnapshot(
                MountKind.Horse, MountedAttackMode.CouchedLance, CombatWeaponKind.Polearm, new Vector3(0f, 0.92f, 0f));
            MountedCombatRuntimeBridge.EvaluateCouchedLance(
                in slowRider, in slowCarrier, new Vector3(0.75f, 0f, 1.8f), 180f, false, Vector3.zero, baseDmg, 5f, out var slowEval);
            Assert.IsFalse(slowEval.CanCouch, "Couched lance must require >= 5.5 m/s carrier speed");
        }

        [Test]
        public void MountedBridge_CarWindowLeanOutMelee_ClearsCabinAndScalesDamageWithSpeed()
        {
            var sedan = new MountedCarrierSnapshot(
                MountKind.CarPassengerRight, new Vector3(-2.35f, 0f, -6.50f), new Vector3(0f, 0f, 10.5f),
                0f, 0.92f, 2.25f, 0.28f, 1.48f);
            var passenger = new MountedRiderSnapshot(
                MountKind.CarPassengerRight, MountedAttackMode.WindowLeanMelee, CombatWeaponKind.Katana,
                new Vector3(0.46f, 0.55f, 0.25f), leanOutRatio: 1.0f);

            // Target standing just outside the right door sweep lane.
            var targetPos = new Vector3(-2.35f + 1.75f, 0f, -6.50f + 0.25f);
            var prevBase = Vector3.zero;
            var prevTip = Vector3.zero;
            var anyHit = false;

            for (var i = 0; i <= 6; i++)
            {
                var frac = i / 6f;
                var hit = MountedCombatRuntimeBridge.EvaluateWindowLeanMelee(
                    in passenger, in sedan, frac, prevBase, prevTip, i > 0,
                    targetPos, -90f, false, 24f, out var eval);
                Assert.IsFalse(eval.ClipsCabin, $"Window lean-out melee clipped sedan cabin at frac={frac:F2}");
                Assert.Greater(eval.SpeedDamageMultiplier, 1.50f);
                if (hit)
                {
                    anyHit = true;
                    Assert.Greater(eval.FinalDamage, 36f);
                }
                prevBase = eval.BladeBaseWorld;
                prevTip = eval.BladeTipWorld;
            }

            Assert.IsTrue(anyHit, "Car-window lean-out katana sweep must strike target outside right door");
        }

        [Test]
        public void MountedBridge_PassengerDriveBy_FiringArcAndVelocityLeadWithZeroCabinClip()
        {
            var sedan = new MountedCarrierSnapshot(
                MountKind.CarPassengerRight, Vector3.zero, new Vector3(0f, 0f, 11.0f),
                0f, 0.92f, 2.25f, 0.28f, 1.48f);
            var passenger = new MountedRiderSnapshot(
                MountKind.CarPassengerRight, MountedAttackMode.PassengerBow, CombatWeaponKind.Bow,
                new Vector3(0.46f, 0.55f, 0.25f), leanOutRatio: 0.9f);

            // Valid target on right (+X) side of sedan: in arc, clears cabin, leads behind (+Z velocity compensation).
            var rightTarget = new Vector3(7.5f, 1.25f, 1.5f);
            var canFireRight = MountedCombatRuntimeBridge.EvaluatePassengerDriveByShot(
                in passenger, in sedan, rightTarget, 32f, applyGravity: true, out var rightEval);
            Assert.IsTrue(canFireRight);
            Assert.IsTrue(rightEval.InFiringArc);
            Assert.IsFalse(rightEval.ClipsCabin);
            Assert.Greater(rightEval.MuzzleWorld.x, sedan.HalfWidth + 0.15f);
            Assert.Less(rightEval.LeadAimDirection.z, 0.1f, "Lead aim must compensate for +Z vehicle speed");

            // Invalid target on opposite (-X) driver side: rejected by passenger firing arc.
            var leftTarget = new Vector3(-7.5f, 1.25f, 1.5f);
            var canFireLeft = MountedCombatRuntimeBridge.EvaluatePassengerDriveByShot(
                in passenger, in sedan, leftTarget, 32f, applyGravity: true, out var leftEval);
            Assert.IsFalse(canFireLeft);
            Assert.IsFalse(leftEval.InFiringArc);
        }

        [Test]
        public void ElevationBridge_ProneAim_Validates028mMuzzleClearanceTightDispersionAndCompressedHurtbox()
        {
            var ok = ElevationCombatRuntimeBridge.EvaluateProneShot(
                new Vector3(0f, 0f, -6f), 0f, 0f, 65f, new Vector3(0f, 1.15f, 6f), out var eval);

            Assert.IsTrue(ok);
            Assert.IsTrue(eval.ClearsGround);
            Assert.AreEqual(ElevationCombatRules.ProneMuzzleHeightM, eval.MuzzleClearanceM, 1e-4f);
            Assert.AreEqual(ElevationCombatRules.ProneHurtboxHeightM, eval.HurtboxHeightM, 1e-4f);
            Assert.Less(eval.DispersionRad, eval.StandingDispersionRad * 0.40f, "Prone must tighten dispersion ~0.36x");
            Assert.Less(eval.FireIntervalScale, 0.85f, "Prone recoil bracing must tighten cadence interval");

            // Shot buried into the ground plane must fail ground clearance.
            var bad = ElevationCombatRuntimeBridge.EvaluateProneShot(
                new Vector3(0f, 0f, -6f), 0f, 0f, 65f, new Vector3(0f, -0.50f, 6f), out var badEval);
            Assert.IsFalse(bad);
            Assert.IsFalse(badEval.ClearsGround);
        }

        [Test]
        public void ElevationBridge_RooftopOverwatch_SteepDownwardShotsAndPolearmClearParapet()
        {
            var platform = new RooftopPlatformSnapshot(
                minX: -5f, maxX: 5f, minZ: -8f, maxZ: -2.4f,
                topY: 5.5f, parapetHeightM: 0.92f, parapetEdgeZ: -2.4f, parapetThicknessM: 0.28f);
            var defender = new ElevationShooterSnapshot(
                new Vector3(0f, 5.5f, -2.75f), 0f, 5.5f, CombatStance.Standing, 70f);

            // Steep downward shot onto a zombie directly below the parapet (-55..-65 deg).
            var streetZombie = new Vector3(0f, 0f, 0.35f);
            var shotOk = ElevationCombatRuntimeBridge.EvaluateRooftopRangedOverwatch(
                in defender, in platform, streetZombie, launchSpeedMps: 45f, isGrenade: false, out var shotEval);
            Assert.IsTrue(shotOk, "Rooftop overwatch shot must clear parapet lip");
            Assert.IsTrue(shotEval.ClearsParapet);
            Assert.Greater(shotEval.MuzzleClearanceAboveParapetM, 0.35f);
            Assert.Less(shotEval.AimPitchDeg, -50f, $"Expected steep downward pitch < -50 deg, got {shotEval.AimPitchDeg:F1}");

            // Downward rooftop polearm thrust onto a ramp climber just below parapet edge.
            var rampClimber = new Vector3(0f, 3.65f, -1.25f);
            var poleHit = ElevationCombatRuntimeBridge.EvaluateRooftopDownwardPolearm(
                in defender, in platform, rampClimber, 180f, false, releaseFrac01: 0.5f, out var poleEval);
            Assert.IsTrue(poleEval.ClearsParapet, "Downward rooftop polearm thrust must clear parapet lip");
            Assert.Less(poleEval.PitchDeg, -45f, $"Expected steep downward polearm pitch, got {poleEval.PitchDeg:F1}");
            Assert.IsTrue(poleHit, "Downward rooftop polearm thrust must strike ramp climber below parapet");
        }

        [Test]
        public void WeaponGraspPoseSyncTool_BuildsValidatedPistolTriggerAndPolearmLeadHandPoses()
        {
            var pistolRight = WeaponGraspPoseSyncTool.BuildPistolRightEntries();
            var poleRight = WeaponGraspPoseSyncTool.BuildPolearmRightEntries();
            var poleLeft = WeaponGraspPoseSyncTool.BuildPolearmLeftEntries();

            Assert.AreEqual(15, pistolRight.Length);
            Assert.AreEqual(15, poleRight.Length);
            Assert.AreEqual(15, poleLeft.Length);

            // Verify Pistol Index proximal bone (RightHandFinger04_01) carries exact -2.05 rad trigger-guard extension.
            var pistolIndex01 = FindBone(pistolRight, "RightHandFinger04_01");
            var expectedPistolIndex = AxisAngle(Vector3.right, -2.05f);
            Assert.Less(AngleDeg(pistolIndex01, expectedPistolIndex), 0.1f,
                "Pistol index proximal must match m1-round-51 PISTOL_GRIP_SPEC (-2.05 rad)");

            // Verify Polearm Lead Left Index middle phalanx (LeftHandFinger04_02) carries exact +1.28 rad shaft wrap.
            var poleLeadIndex02 = FindBone(poleLeft, "LeftHandFinger04_02");
            var expectedPoleLead = AxisAngle(Vector3.right, 1.28f);
            Assert.Less(AngleDeg(poleLeadIndex02, expectedPoleLead), 0.1f,
                "Polearm lead index must match m1-round-51 POLE_LEAD_CURL_SPEC (+1.28 rad)");
        }

        [Test]
        public void WeaponGripCatalog_StyleGraspLookup_ReturnsPistolAndPolearmAndFallsBackCleanly()
        {
            var catalog = ScriptableObject.CreateInstance<WeaponGripCatalog>();
            var pistolRight = ScriptableObject.CreateInstance<HandGraspPoseAsset>();
            var poleRight = ScriptableObject.CreateInstance<HandGraspPoseAsset>();
            var poleLeft = ScriptableObject.CreateInstance<HandGraspPoseAsset>();

            try
            {
                pistolRight.SetPoses(WeaponGraspPoseSyncTool.BuildPistolRightEntries());
                poleRight.SetPoses(WeaponGraspPoseSyncTool.BuildPolearmRightEntries());
                poleLeft.SetPoses(WeaponGraspPoseSyncTool.BuildPolearmLeftEntries());
                WeaponGraspPoseSyncTool.ApplyValidatedOverridesToCatalog(catalog, pistolRight, poleRight, poleLeft);

                Assert.IsTrue(catalog.TryGetGraspPosesForStyle(
                    "HumanMale", WeaponGripCatalog.GripHoldStyle.Pistol, out var pR, out _));
                Assert.AreSame(pistolRight, pR);

                Assert.IsTrue(catalog.TryGetGraspPosesForStyle(
                    "HumanFemale", WeaponGripCatalog.GripHoldStyle.Polearm, out var plR, out var plL));
                Assert.AreSame(poleRight, plR);
                Assert.AreSame(poleLeft, plL);

                // Unconfigured style (Bow) falls back cleanly to TryGetGraspPoses without throwing.
                var hasBow = catalog.TryGetGraspPosesForStyle(
                    "HumanMale", WeaponGripCatalog.GripHoldStyle.Bow, out var bR, out var bL);
                Assert.IsFalse(hasBow);
                Assert.IsNull(bR);
                Assert.IsNull(bL);
            }
            finally
            {
                Object.DestroyImmediate(pistolRight);
                Object.DestroyImmediate(poleRight);
                Object.DestroyImmediate(poleLeft);
                Object.DestroyImmediate(catalog);
            }
        }

        private static Quaternion AxisAngle(Vector3 axis, float radians)
        {
            var n = axis.normalized;
            var half = radians * 0.5f;
            var s = Mathf.Sin(half);
            return new Quaternion(n.x * s, n.y * s, n.z * s, Mathf.Cos(half));
        }

        private static float AngleDeg(Quaternion a, Quaternion b)
        {
            var dot = Mathf.Clamp(Mathf.Abs(Quaternion.Dot(a, b)), 0f, 1f);
            return 2f * Mathf.Acos(dot) * Mathf.Rad2Deg;
        }

        private static Quaternion FindBone(HandGraspPoseAsset.BoneRotationEntry[] entries, string boneName)
        {
            for (var i = 0; i < entries.Length; i++)
            {
                if (entries[i].bone == boneName) return entries[i].rotation;
            }

            Assert.Fail($"Expected bone '{boneName}' in grasp pose entries");
            return Quaternion.identity;
        }
    }
}
