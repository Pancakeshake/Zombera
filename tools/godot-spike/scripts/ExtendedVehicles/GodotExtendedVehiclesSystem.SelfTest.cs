// GodotExtendedVehiclesSystem.SelfTest.cs — Zero-GPU headless self-tests for G58 extended fleet
// covering Helicopter flight, Motorcycle counter-steer lean, Trailer hitch articulation, Tank turret,
// Sirens, non-inverted Suspension pitch/roll sign, progressive Engine Damage smoke/spark tiers,
// Police/Ambulance/Fire alternating red-blue Lightbars + vehicle signal lights, and Door swing cues.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotExtendedVehiclesSystem
    {
        public ExtendedVehiclesSelfTestReport RunHeadlessSelfTest()
        {
            var sim = new GodotExtendedVehiclesSystem();
            int archetypes = ExtendedVehicleCatalog.Archetypes.Count;
            const float dt = 1f / 30f;

            bool heliOk = VerifyHelicopterFlight(sim, dt);
            bool motoOk = VerifyMotorcycleLean();
            bool trailerOk = VerifyTrailerHitch(dt);
            bool turretOk = VerifyTankTurret(sim, dt);
            int roadblocks = ExtendedVehicleCatalog.RoadblockSites(6).Count;
            bool sirenOk = VerifySirenToggle(sim);

            bool suspensionSignOk = VerifySuspensionSign();
            bool damageTiersOk = VerifyEngineDamageTiers();
            bool lightbarsOk = VerifyLightbarsAndSignals();
            bool doorAnimOk = VerifyDoorSwingAnimation();
            bool headlightAnchorOk = HeadlightAnchorSelfTest();
            bool k9ClearanceOk = GodotVehicleLampAnchors.VerifyK9TrunkClearance();

            bool ok = archetypes >= 10 && heliOk && motoOk && trailerOk && turretOk && sirenOk && roadblocks == 6
                && suspensionSignOk && damageTiersOk && lightbarsOk && doorAnimOk
                && headlightAnchorOk && k9ClearanceOk;
            return new ExtendedVehiclesSelfTestReport(
                ok, archetypes, heliOk, motoOk, trailerOk, turretOk, sirenOk, roadblocks,
                suspensionSignOk, damageTiersOk, lightbarsOk, doorAnimOk, headlightAnchorOk, k9ClearanceOk);
        }

        public bool HeadlightAnchorSelfTest()
        {
            var aabbs = new System.Collections.Generic.List<Aabb>(16)
            {
                PoliceBodyAabb, AmbulanceBodyAabb, FireBodyAabb, TruckBodyAabb, TrailerBodyAabb
            };
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem actorSys)
                actorSys.Vehicles?.CollectLoadedVehicleAabbs(aabbs);
            return GodotVehicleLampAnchors.HeadlightAnchorSelfTest(aabbs);
        }

        private static bool VerifyHelicopterFlight(GodotExtendedVehiclesSystem sim, float dt)
        {
            const float groundY = 0f;
            sim.HeliAltitude = groundY;
            for (int i = 0; i < 120; i++) sim.StepHeli(0.75f, groundY, dt);
            bool climbed = sim.HeliAltitude - groundY > 15f;
            for (int i = 0; i < 400; i++) sim.StepHeli(0.30f, groundY, dt);
            bool landed = sim.HeliAltitude - groundY < 0.5f;
            return climbed && landed && sim.HeliFuel < 100f;
        }

        private static bool VerifyMotorcycleLean()
        {
            float lean = ExtendedVehicleCatalog.VehicleMath.LeanDegrees(15f, 0.4f);
            float clamped = ExtendedVehicleCatalog.VehicleMath.LeanDegrees(50f, 1.5f);
            return lean > 5f && lean <= 38f && MathF.Abs(clamped - 38f) < 0.01f;
        }

        private static bool VerifyTrailerHitch(float dt)
        {
            var truck = new Vector2(0f, 0f);
            var trailer = new Vector2(-HitchLengthM, 0f);
            var trailerHeading = new Vector2(1f, 0f);
            var truckHeading = new Vector2(1f, 0f);
            bool jackOk = true, behind = true;

            for (int i = 0; i < 200; i++)
            {
                float turn = i > 60 ? 0.03f : 0f;
                truckHeading = Rotate(truckHeading, turn).Normalized();
                truck += truckHeading * (12f * dt);
                StepTrailerHitch(ref trailer, ref trailerHeading, truck, truckHeading, HitchLengthM, MaxJackknifeRad);
                if (MathF.Abs(AngleBetween(truckHeading, -trailerHeading)) > MaxJackknifeRad + 0.001f) jackOk = false;
                if ((truck - trailer).Dot(truckHeading) <= 0f) behind = false;
            }
            float followErr = MathF.Abs((trailer - truck).Length() - HitchLengthM);
            return followErr < 0.25f && jackOk && behind;
        }

        private static bool VerifyTankTurret(GodotExtendedVehiclesSystem sim, float dt)
        {
            float targetBearing = 2.3f, az = 0f;
            const float slew = 1.5f;
            for (int i = 0; i < 200; i++)
            {
                float diff = Wrap(targetBearing - az);
                az += MathF.Sign(diff) * MathF.Min(MathF.Abs(diff), slew * dt);
            }
            sim.FireCannon();
            return MathF.Abs(Wrap(targetBearing - az)) < 0.05f && sim.ShellsFired > 0;
        }

        private static bool VerifySirenToggle(GodotExtendedVehiclesSystem sim)
        {
            bool initial = sim.SirenOn;
            sim.ToggleSiren();
            bool toggled = sim.SirenOn;
            sim.ToggleSiren();
            return toggled != initial && sim.SirenOn == initial;
        }

        public static bool VerifySuspensionSign()
        {
            // 1) Hill higher on LEFT (+X) => slopeRoll > 0, basis.X.Y > 0 (left lifted), basis.Y.X < 0 (roof tilts away from hill, NEVER into hill).
            VehicleSuspensionSolver.ComputeGroundSlope(0f, 0f, yLeft: 0.45f, yRight: 0f, 3.0f, 1.8f, out _, out float rollLeftHill);
            var bLeftHill = VehicleSuspensionSolver.BuildUprightBasis(0f, 0f, rollLeftHill);
            bool leftHillOk = rollLeftHill > 0.10f && bLeftHill.X.Y > 0.10f && bLeftHill.Y.X < -0.10f && bLeftHill.Y.Y > 0.85f;

            // 2) Hill higher on RIGHT (-X) => slopeRoll < 0, basis.X.Y < 0 (right lifted), basis.Y.X > 0 (roof tilts away from right hill).
            VehicleSuspensionSolver.ComputeGroundSlope(0f, 0f, yLeft: 0f, yRight: 0.45f, 3.0f, 1.8f, out _, out float rollRightHill);
            var bRightHill = VehicleSuspensionSolver.BuildUprightBasis(0f, 0f, rollRightHill);
            bool rightHillOk = rollRightHill < -0.10f && bRightHill.X.Y < -0.10f && bRightHill.Y.X > 0.10f && bRightHill.Y.Y > 0.85f;

            // 3) Uphill ahead (yFront > yRear) => slopePitch < 0, nose +Z lifts (+Y).
            VehicleSuspensionSolver.ComputeGroundSlope(yFront: 0.6f, yRear: 0f, 0f, 0f, 3.0f, 1.8f, out float pitchUphill, out _);
            var bUphill = VehicleSuspensionSolver.BuildUprightBasis(0f, pitchUphill, 0f);
            bool uphillOk = pitchUphill < -0.10f && bUphill.Z.Y > 0.10f;

            // 4) Braking (longAccel < 0) => nose DIVE (pitch > 0, basis.Z.Y < 0); Accel (longAccel > 0) => rear SQUAT (pitch < 0, basis.Z.Y > 0).
            var brakeState = default(VehicleSuspensionState);
            var accelState = default(VehicleSuspensionState);
            for (int i = 0; i < 20; i++)
            {
                VehicleSuspensionSolver.Step(ref brakeState, 0f, 0f, 0f, 0f, 3.0f, 1.8f, longAccelMps2: -8.5f, latAccelMps2: 0f, dt: 0.05f);
                VehicleSuspensionSolver.Step(ref accelState, 0f, 0f, 0f, 0f, 3.0f, 1.8f, longAccelMps2: 7.0f, latAccelMps2: 0f, dt: 0.05f);
            }
            var bDive = VehicleSuspensionSolver.BuildUprightBasis(0f, brakeState.TotalPitchRad, brakeState.TotalRollRad);
            var bSquat = VehicleSuspensionSolver.BuildUprightBasis(0f, accelState.TotalPitchRad, accelState.TotalRollRad);
            bool diveSquatOk = brakeState.DynamicPitchRad > 0.04f && bDive.Z.Y < -0.03f
                && accelState.DynamicPitchRad < -0.04f && bSquat.Z.Y > 0.03f;

            // 5) Left turn (+latAccel) => outward body lean toward -X right (roll > 0, roof basis.Y.X < 0); Right turn is opposite.
            var turnL = default(VehicleSuspensionState);
            var turnR = default(VehicleSuspensionState);
            for (int i = 0; i < 20; i++)
            {
                VehicleSuspensionSolver.Step(ref turnL, 0f, 0f, 0f, 0f, 3.0f, 1.8f, 0f, latAccelMps2: 6.0f, dt: 0.05f);
                VehicleSuspensionSolver.Step(ref turnR, 0f, 0f, 0f, 0f, 3.0f, 1.8f, 0f, latAccelMps2: -6.0f, dt: 0.05f);
            }
            var bTurnL = VehicleSuspensionSolver.BuildUprightBasis(0f, 0f, turnL.TotalRollRad);
            var bTurnR = VehicleSuspensionSolver.BuildUprightBasis(0f, 0f, turnR.TotalRollRad);
            bool turnLeanOk = turnL.DynamicRollRad > 0.04f && bTurnL.Y.X < -0.03f
                && turnR.DynamicRollRad < -0.04f && bTurnR.Y.X > 0.03f
                && MathF.Abs(bTurnL.Determinant() - 1f) < 0.002f;

            return leftHillOk && rightHillOk && uphillOk && diveSquatOk && turnLeanOk;
        }

        public static bool VerifyEngineDamageTiers()
        {
            var tHealthy = EngineDamageFxEvaluator.Classify(82f);
            var tSteam = EngineDamageFxEvaluator.Classify(52f);
            var tSmoke = EngineDamageFxEvaluator.Classify(24f);
            var tFlame = EngineDamageFxEvaluator.Classify(7f);

            bool tiersOk = tHealthy == EngineDamageTier.Healthy
                && tSteam == EngineDamageTier.LightSteam
                && tSmoke == EngineDamageTier.ThickSmokeSputter
                && tFlame == EngineDamageTier.FlameSparks;

            bool ratesOk = EngineDamageFxEvaluator.SmokeEmitRateHz(tHealthy) == 0f
                && EngineDamageFxEvaluator.SmokeEmitRateHz(tSteam) > 0f
                && EngineDamageFxEvaluator.SmokeEmitRateHz(tSmoke) > EngineDamageFxEvaluator.SmokeEmitRateHz(tSteam)
                && EngineDamageFxEvaluator.SparkEmitRateHz(tSmoke) == 0f
                && EngineDamageFxEvaluator.SparkEmitRateHz(tFlame) > 0f;

            bool steamLighterThanSmoke = EngineDamageFxEvaluator.SmokeColorSrgb(tSteam).R > EngineDamageFxEvaluator.SmokeColorSrgb(tSmoke).R + 0.35f;

            bool sawSputterOn = false, sawSputterOff = false;
            for (int i = 0; i < 40; i++)
            {
                bool sp = EngineDamageFxEvaluator.IsSputtering(20f, i * 0.05f);
                sawSputterOn |= sp;
                sawSputterOff |= !sp;
            }
            bool noHealthySputter = !EngineDamageFxEvaluator.IsSputtering(50f, 0.25f);
            return tiersOk && ratesOk && steamLighterThanSmoke && sawSputterOn && sawSputterOff && noHealthySputter;
        }

        public static bool VerifyLightbarsAndSignals()
        {
            bool emergencyOk = VerifyEmergencyServiceCycle(EmergencyServiceKind.Police)
                && VerifyEmergencyServiceCycle(EmergencyServiceKind.Ambulance)
                && VerifyEmergencyServiceCycle(EmergencyServiceKind.Fire);

            var lBrake = default(VehicleLightingState);
            VehicleLightingSolver.Evaluate(ref lBrake, 8f, -5.5f, true, false, 0f, false, false, EmergencyServiceKind.None, false, 0.1f);
            var lRev = default(VehicleLightingState);
            VehicleLightingSolver.Evaluate(ref lRev, -2.5f, 0f, false, false, 0f, false, false, EmergencyServiceKind.None, false, 0.1f);
            var lTurnLeft = default(VehicleLightingState);
            VehicleLightingSolver.Evaluate(ref lTurnLeft, 6f, 0f, false, false, 0.65f, true, false, EmergencyServiceKind.None, false, 0.05f);
            var lTurnRight = default(VehicleLightingState);
            VehicleLightingSolver.Evaluate(ref lTurnRight, 6f, 0f, false, false, -0.65f, true, false, EmergencyServiceKind.None, false, 0.05f);
            var lHazard = default(VehicleLightingState);
            VehicleLightingSolver.Evaluate(ref lHazard, 0f, 0f, false, false, 0f, false, true, EmergencyServiceKind.None, false, 0.05f);

            bool signalsOk = lBrake.BrakeLightsOn && !lBrake.ReverseLightsOn
                && lRev.ReverseLightsOn && !lRev.BrakeLightsOn
                && lTurnLeft.LeftBlinkerLit && !lTurnLeft.RightBlinkerLit
                && lTurnRight.RightBlinkerLit && !lTurnRight.LeftBlinkerLit
                && lHazard.LeftBlinkerLit && lHazard.RightBlinkerLit;
            return emergencyOk && signalsOk;
        }

        private static bool VerifyEmergencyServiceCycle(EmergencyServiceKind kind)
        {
            bool sawRedOnly = false, sawBlueOnly = false;
            var lights = default(VehicleLightingState);
            for (int i = 0; i < 16; i++)
            {
                VehicleLightingSolver.Evaluate(ref lights, 0f, 0f, false, false, 0f, true, false, kind, true, i * 0.06f);
                if (lights.EmergencyRedLit && !lights.EmergencyBlueLit) sawRedOnly = true;
                if (lights.EmergencyBlueLit && !lights.EmergencyRedLit) sawBlueOnly = true;
            }
            VehicleLightingSolver.Evaluate(ref lights, 0f, 0f, false, false, 0f, true, false, kind, false, 0.1f);
            return sawRedOnly && sawBlueOnly && !lights.EmergencyRedLit && !lights.EmergencyBlueLit;
        }

        public static bool VerifyDoorSwingAnimation()
        {
            var doors = default(VehicleDoorSwingState);
            VehicleDoorSwingSolver.TriggerEnterExitCue(ref doors, driverSide: true, openAngleRad: 1.08f, holdSec: 0.35f);

            float peakAngle = 0f;
            for (int i = 0; i < 30; i++)
            {
                VehicleDoorSwingSolver.Step(ref doors, 0.03f);
                if (doors.DriverAngleRad > peakAngle) peakAngle = doors.DriverAngleRad;
            }
            for (int i = 0; i < 50; i++)
                VehicleDoorSwingSolver.Step(ref doors, 0.04f);

            // Verify A-pillar hinged panels swing OUTWARD on both sides (zero inward cabin clipping).
            VehicleDoorSwingSolver.ComputeDoorPanelTransform(
                Vector3.Zero, Basis.Identity, driverSide: true, swingAngleRad: 1.0f,
                0.94f, 0.8f, 0.6f, 1.04f, out var drvHinge, out _, out var drvCenter);
            VehicleDoorSwingSolver.ComputeDoorPanelTransform(
                Vector3.Zero, Basis.Identity, driverSide: false, swingAngleRad: 1.0f,
                0.94f, 0.8f, 0.6f, 1.04f, out var paxHinge, out _, out var paxCenter);

            bool outwardOk = drvCenter.X > drvHinge.X + 0.30f && paxCenter.X < paxHinge.X - 0.30f;
            return peakAngle >= 0.90f && doors.DriverAngleRad <= 0.03f && outwardOk;
        }
    }
}
