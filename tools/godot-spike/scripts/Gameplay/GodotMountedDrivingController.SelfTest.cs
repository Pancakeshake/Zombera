// GodotMountedDrivingController.SelfTest.cs — Zero-GPU headless self-tests verifying
// (1) moving traffic & parked vehicle OBB blocking + speed-scaled impact damage + cooldown guard,
// (2) civilian carjacking ejects visible driver + raises Wanted heat + suppresses ghost AI slot,
// (3) driving to a new coordinate, exiting, and re-entering that exact parked vehicle cleanly.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public readonly struct MountedVehicleSelfTestReport
    {
        public readonly bool Ok;
        public readonly bool TrafficCarBlocksAndDamagesOk;
        public readonly bool CarjackEjectsAndRaisesWantedOk;
        public readonly bool ExitAndReenterCarOk;
        public readonly int ImpactDamageHp;
        public readonly int WantedHeatAfterHijack;
        public readonly int EjectedDrivers;
        public readonly int ReenteredVehicleId;

        public MountedVehicleSelfTestReport(
            bool ok, bool trafficBlocksAndDamagesOk, bool carjackOk, bool exitReenterOk,
            int impactDmg, int wantedHeat, int ejectedDrivers, int reenteredId)
        {
            Ok = ok;
            TrafficCarBlocksAndDamagesOk = trafficBlocksAndDamagesOk;
            CarjackEjectsAndRaisesWantedOk = carjackOk;
            ExitAndReenterCarOk = exitReenterOk;
            ImpactDamageHp = impactDmg;
            WantedHeatAfterHijack = wantedHeat;
            EjectedDrivers = ejectedDrivers;
            ReenteredVehicleId = reenteredId;
        }

        public string FormatSmokeLine() =>
            $"[MountedDriving] SelfTest={(Ok ? "PASS" : "FAIL")} " +
            $"TrafficCarBlocksAndDamagesOk={TrafficCarBlocksAndDamagesOk} " +
            $"CarjackEjectsAndRaisesWantedOk={CarjackEjectsAndRaisesWantedOk} " +
            $"ExitAndReenterCarOk={ExitAndReenterCarOk} " +
            $"ImpactDmg={ImpactDamageHp} WantedHeat={WantedHeatAfterHijack} " +
            $"EjectedDrivers={EjectedDrivers} ReenteredId={ReenteredVehicleId}";
    }

    public sealed partial class GodotMountedDrivingController
    {
        public static MountedVehicleSelfTestReport RunHeadlessSelfTest()
        {
            var trafficOk = VerifyTrafficCarBlocksAndDamages(out var impactDmg);
            var hijackOk = VerifyCarjackEjectsAndRaisesWanted(out var wantedHeat, out var ejectedCount, out var stolenCtrl, out var stolenId);
            var reenterOk = VerifyExitAndReenterCar(stolenCtrl, stolenId, out var reenteredId);
            var ok = trafficOk && hijackOk && reenterOk;
            return new MountedVehicleSelfTestReport(ok, trafficOk, hijackOk, reenterOk, impactDmg, wantedHeat, ejectedCount, reenteredId);
        }

        private static bool VerifyTrafficCarBlocksAndDamages(out int firstImpactDmg)
        {
            var ctrl = new GodotMountedDrivingController();
            var movingAgent = new AutonomousTrafficAgent
            {
                AgentId = 7101, VehicleKind = "svp_sedan1",
                X = 10f, Y = 0f, Z = 10f, YawRad = 0.35f,
                TargetSpeedMps = 8.5f, CurrentSpeedMps = 8.5f
            };
            var agents = new List<AutonomousTrafficAgent> { movingAgent };
            var simCars = new List<WorldSimCarDto>();

            // 1. Moving car hits on-foot player inside rotated OBB -> pushes strictly out + deals speed-scaled damage + brakes car
            float px = 10.2f, pz = 10.4f;
            var hit1 = ctrl.ResolveTrafficAndParkedCarCollision(ref px, ref pz, 0.05f, simCars, agents, null, out var rep1);
            firstImpactDmg = rep1.DamageHp;
            var pushedOutside1 = !TryPushOutRotatedObb(ref px, ref pz, movingAgent.X, movingAgent.Z, movingAgent.YawRad, 1.05f, 2.35f, PlayerOnFootRadiusM, out _);
            var brakedOk = movingAgent.CurrentSpeedMps <= 0.01f && movingAgent.TargetSpeedMps <= 0.01f;

            // 2. Cooldown guard: immediate overlap still pushes player out, but deals 0 HP damage during 0.85s invuln
            movingAgent.CurrentSpeedMps = 8.5f;
            float px2 = 10.1f, pz2 = 10.2f;
            var hit2 = ctrl.ResolveTrafficAndParkedCarCollision(ref px2, ref pz2, 0.05f, simCars, agents, null, out var rep2);
            var pushedOutside2 = !TryPushOutRotatedObb(ref px2, ref pz2, movingAgent.X, movingAgent.Z, movingAgent.YawRad, 1.05f, 2.35f, PlayerOnFootRadiusM, out _);
            var cooldownGuarded = hit2 && rep2.Blocked && !rep2.HitByMovingCar && rep2.DamageHp == 0;

            // 3. Parked vehicle blocks without dealing impact damage
            ctrl.RegisterOwnedParkedVehicle(new Vector3(40f, 0f, 40f), 0f, "svp_jeep1", "SUV", 75f, isPrimary: true);
            float pkX = 40.2f, pkZ = 40.3f;
            var parkedHit = ctrl.ResolveTrafficAndParkedCarCollision(ref pkX, ref pkZ, 0.05f, simCars, null, null, out var repPark);
            var parkedBlockedOnly = parkedHit && repPark.Blocked && !repPark.HitByMovingCar && repPark.DamageHp == 0;

            return hit1 && rep1.Blocked && rep1.HitByMovingCar && rep1.DamageHp >= 8 && rep1.DamageHp <= 45
                && rep1.KnockbackDistM >= 1.4f && pushedOutside1 && brakedOk
                && pushedOutside2 && cooldownGuarded && parkedBlockedOnly;
        }

        private static bool VerifyCarjackEjectsAndRaisesWanted(
            out int wantedHeat, out int ejectedCount, out GodotMountedDrivingController ctrl, out int stolenId)
        {
            ctrl = new GodotMountedDrivingController();
            var wantedSys = new GodotFactionPatrolAndWantedSystem();
            var civilianCar = new AutonomousTrafficAgent
            {
                AgentId = 7202, VehicleKind = "svp_car1",
                X = 25f, Y = 0f, Z = 40f, YawRad = 0.25f,
                TargetSpeedMps = 8.0f, CurrentSpeedMps = 8.0f
            };
            var agents = new List<AutonomousTrafficAgent> { civilianCar };

            var outcome = ctrl.TryEnterNearestVehicle(
                new Vector2(26.4f, 40.0f), 0f, 4.5f, null, agents, null,
                main: null, visualParent: null, audio: null, combatFeedback: null, terrain: null, wantedOverride: wantedSys);

            wantedHeat = wantedSys.WantedState.Heat;
            ejectedCount = ctrl.TotalDriversEjected;
            stolenId = outcome.VehicleId;
            var ghostCleared = (civilianCar.X - 25f) * (civilianCar.X - 25f) + (civilianCar.Z - 40f) * (civilianCar.Z - 40f) >= 36f;

            ctrl.UpdateEjectedDrivers(0.30f, null, null);
            return outcome.Entered && outcome.WasHijack && stolenId > 0
                && wantedHeat > 0 && wantedSys.WantedState.WantedLevel >= 1
                && ejectedCount == 1 && !string.IsNullOrEmpty(ctrl.LastEjectedDriverBark)
                && ghostCleared;
        }

        private static bool VerifyExitAndReenterCar(GodotMountedDrivingController ctrl, int stolenId, out int reenteredId)
        {
            reenteredId = 0;
            if (ctrl == null || stolenId <= 0) return false;

            var enterMeta = new PlaytestWorldMetaSnapshot { InVehicle = true };
            ctrl.SyncMountState(enterMeta, new Vector2(25f, 40f), 0.25f, 0f);

            var stepRep = ctrl.StepProgrammatic(1.0f, 0.10f, 1.4f, boost: false, null, null, null, null, null);
            float x2 = stepRep.EndX, z2 = stepRep.EndZ;
            var movedFar = stepRep.DistanceMovedM > 4.0f;

            // Exit at new world coordinate (x2, z2)
            var exitMeta = new PlaytestWorldMetaSnapshot { InVehicle = false };
            ctrl.SyncMountState(exitMeta, new Vector2(x2, z2), ctrl.YawRad, 0f);
            var exitedOk = ctrl.JustExitedVehicle && !ctrl.IsActive;

            // Re-enter at (x2 + 1.5, z2) with empty traffic lists -> must find exact parked vehicle!
            var reenter = ctrl.TryEnterNearestVehicle(
                new Vector2(x2 + 1.5f, z2), 0f, 4.5f, null, null, null,
                main: null, visualParent: null, audio: null, combatFeedback: null, terrain: null);
            reenteredId = reenter.VehicleId;

            ctrl.SyncMountState(enterMeta, new Vector2(x2 + 1.5f, z2), ctrl.YawRad, 0f);
            var posMatch = MathF.Abs(ctrl.Position.X - x2) < 0.25f && MathF.Abs(ctrl.Position.Z - z2) < 0.25f;

            return movedFar && exitedOk && reenter.Entered && !reenter.WasHijack
                && reenteredId == stolenId && ctrl.IsActive && posMatch
                && string.Equals(reenter.Kind, "svp_car1", StringComparison.OrdinalIgnoreCase);
        }
    }
}
