// GodotVehicleFeelModels.cs — Shared headless-safe models & deterministic math for vehicle driving feel:
// 2nd-order weight-transfer suspension (brake dive, accel squat, outward turn lean, non-inverted hill roll),
// brake/reverse/turn-signal lights, Police/Ambulance/Fire alternating red-blue lightbars,
// progressive engine damage smoke/spark tiers (<65% steam, <35% dark smoke+sputter, <10% flame sparks),
// and A-pillar hinged door swing animation cues. Zero GC, zero UnityEngine refs.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum EmergencyServiceKind : byte
    {
        None = 0,
        Police = 1,
        Ambulance = 2,
        Fire = 3
    }

    public enum EngineDamageTier : byte
    {
        Healthy = 0,
        LightSteam = 1,
        ThickSmokeSputter = 2,
        FlameSparks = 3
    }

    public struct VehicleSuspensionState
    {
        public float SlopePitchRad;
        public float SlopeRollRad;
        public float DynamicPitchRad;
        public float DynamicPitchVel;
        public float DynamicRollRad;
        public float DynamicRollVel;
        public float DynamicHeaveM;
        public float TotalPitchRad;
        public float TotalRollRad;
    }

    public struct VehicleLightingState
    {
        public bool HeadlightsOn;
        public bool TailLightsOn;
        public bool BrakeLightsOn;
        public bool ReverseLightsOn;
        public bool LeftBlinkerLit;
        public bool RightBlinkerLit;
        public bool HazardActive;
        public bool EmergencyRedLit;
        public bool EmergencyBlueLit;
        public bool EmergencyAccentLit;
        public Color EmergencyAccentSrgb;
    }

    public struct VehicleDoorSwingState
    {
        public float DriverAngleRad;
        public float DriverVelRad;
        public float DriverTargetRad;
        public float DriverHoldSec;
        public bool DriverAutoClose;

        public float PassengerAngleRad;
        public float PassengerVelRad;
        public float PassengerTargetRad;
        public float PassengerHoldSec;
        public bool PassengerAutoClose;

        public bool AnyDoorMoving =>
            DriverAngleRad > 0.01f || DriverTargetRad > 0.01f
            || PassengerAngleRad > 0.01f || PassengerTargetRad > 0.01f;
    }

    // Right-handed Godot vehicle frame (forward +Z, up +Y, left +X, right -X):
    //   +Pitch around +X => nose +Z drops (downhill / braking dive)
    //   -Pitch around +X => nose +Z lifts (uphill / acceleration squat)
    //   +Roll  around +Z => left +X rises, roof normal tilts toward -X (hill higher on left / left-turn outward lean)
    //   -Roll  around +Z => right -X rises, roof normal tilts toward +X (hill higher on right / right-turn outward lean)
    public static class VehicleSuspensionSolver
    {
        public const float MaxSlopePitchRad = 0.34f;
        public const float MaxSlopeRollRad = 0.28f;
        public const float MaxTotalPitchRad = 0.38f;
        public const float MaxTotalRollRad = 0.32f;

        private const float PitchStiffness = 42f;
        private const float PitchDamping = 10.5f;
        private const float RollStiffness = 38f;
        private const float RollDamping = 9.8f;

        public static void ComputeGroundSlope(
            float yFront, float yRear, float yLeft, float yRight,
            float wheelbaseM, float trackWidthM,
            out float slopePitchRad, out float slopeRollRad)
        {
            float safeWheelbase = MathF.Max(0.6f, wheelbaseM);
            float safeTrack = MathF.Max(0.5f, trackWidthM);
            // Uphill ahead (yFront > yRear) => negative pitch (nose lifts +Y).
            slopePitchRad = Math.Clamp(MathF.Atan2(yRear - yFront, safeWheelbase), -MaxSlopePitchRad, MaxSlopePitchRad);
            // Hill higher on local +X left (yLeft > yRight) => positive roll (lifts +X, tilts roof away from hill).
            slopeRollRad = Math.Clamp(MathF.Atan2(yLeft - yRight, safeTrack), -MaxSlopeRollRad, MaxSlopeRollRad);
        }

        public static void Step(
            ref VehicleSuspensionState state,
            float yFront, float yRear, float yLeft, float yRight,
            float wheelbaseM, float trackWidthM,
            float longAccelMps2, float latAccelMps2, float dt)
        {
            ComputeGroundSlope(yFront, yRear, yLeft, yRight, wheelbaseM, trackWidthM, out state.SlopePitchRad, out state.SlopeRollRad);

            // Braking (longAccel < 0) => positive pitch (nose dive); Acceleration (longAccel > 0) => negative pitch (rear squat).
            float targetDynPitch = Math.Clamp(-longAccelMps2 * 0.0115f, -0.095f, 0.115f);
            // Left turn (+latAccel toward +X) => centrifugal lean outward toward -X right => positive roll.
            float targetDynRoll = Math.Clamp(latAccelMps2 * 0.014f, -0.105f, 0.105f);

            float remaining = Math.Clamp(dt, 0f, 0.15f);
            while (remaining > 0.0001f)
            {
                float step = MathF.Min(0.025f, remaining);
                StepSpring(ref state.DynamicPitchRad, ref state.DynamicPitchVel, targetDynPitch, PitchStiffness, PitchDamping, step);
                StepSpring(ref state.DynamicRollRad, ref state.DynamicRollVel, targetDynRoll, RollStiffness, RollDamping, step);
                remaining -= step;
            }

            float targetHeave = -Math.Clamp(MathF.Abs(longAccelMps2) * 0.0035f + MathF.Abs(latAccelMps2) * 0.0025f, 0f, 0.055f);
            float blend = 1f - MathF.Exp(-10f * Math.Clamp(dt, 0.001f, 0.1f));
            state.DynamicHeaveM = Mathf.Lerp(state.DynamicHeaveM, targetHeave, blend);
            state.TotalPitchRad = Math.Clamp(state.SlopePitchRad + state.DynamicPitchRad, -MaxTotalPitchRad, MaxTotalPitchRad);
            state.TotalRollRad = Math.Clamp(state.SlopeRollRad + state.DynamicRollRad, -MaxTotalRollRad, MaxTotalRollRad);
        }

        public static Basis BuildUprightBasis(float yawRad, float totalPitchRad, float totalRollRad)
        {
            float p = Math.Clamp(totalPitchRad, -MaxTotalPitchRad, MaxTotalPitchRad);
            float r = Math.Clamp(totalRollRad, -MaxTotalRollRad, MaxTotalRollRad);
            return Basis.FromEuler(new Vector3(p, yawRad, r));
        }

        private static void StepSpring(ref float value, ref float vel, float target, float stiffness, float damping, float dt)
        {
            float acc = (target - value) * stiffness - vel * damping;
            vel += acc * dt;
            value += vel * dt;
        }
    }

    public static class VehicleLightingSolver
    {
        public static readonly Color SrgbBrakeBright = new(1.00f, 0.08f, 0.06f);
        public static readonly Color SrgbTailDim = new(0.55f, 0.06f, 0.05f);
        public static readonly Color SrgbReverseWhite = new(0.96f, 0.98f, 1.00f);
        public static readonly Color SrgbBlinkerAmber = new(1.00f, 0.62f, 0.06f);
        public static readonly Color SrgbEmergencyRed = new(1.00f, 0.07f, 0.09f);
        public static readonly Color SrgbEmergencyBlue = new(0.08f, 0.42f, 1.00f);
        public static readonly Color SrgbEmergencyWhite = new(0.96f, 0.98f, 1.00f);
        public static readonly Color SrgbEmergencyAmber = new(1.00f, 0.58f, 0.06f);
        public static readonly Color SrgbTrunkLootGold = new(0.98f, 0.76f, 0.18f);

        public static void Evaluate(
            ref VehicleLightingState lights,
            float speedMps, float longAccelMps2,
            bool isBraking, bool handbrake,
            float steerInput, bool headlightsOn, bool hazardOn,
            EmergencyServiceKind emergencyKind, bool sirenOn, float clockSec)
        {
            lights.HeadlightsOn = headlightsOn;
            lights.BrakeLightsOn = isBraking || handbrake || (longAccelMps2 < -1.8f && speedMps > 0.35f);
            // Keep parked, unbraked vehicles dark at the rear so stationary trunks never show detached red lamps.
            lights.TailLightsOn = lights.BrakeLightsOn || (headlightsOn && MathF.Abs(speedMps) > 0.10f);
            lights.ReverseLightsOn = speedMps < -0.20f;
            lights.HazardActive = hazardOn;

            bool blinkPhase = ((int)(MathF.Max(0f, clockSec) * 4.4f) & 1) == 0;
            // Steer convention matches GodotMountedDrivingController: +steer = left turn, -steer = right turn.
            bool leftSignal = hazardOn || steerInput > 0.18f;
            bool rightSignal = hazardOn || steerInput < -0.18f;
            lights.LeftBlinkerLit = leftSignal && blinkPhase;
            lights.RightBlinkerLit = rightSignal && blinkPhase;

            EvaluateEmergencyLightbar(ref lights, emergencyKind, sirenOn, clockSec);
        }

        private static void EvaluateEmergencyLightbar(
            ref VehicleLightingState lights, EmergencyServiceKind kind, bool sirenOn, float clockSec)
        {
            if (kind == EmergencyServiceKind.None || !sirenOn)
            {
                lights.EmergencyRedLit = false;
                lights.EmergencyBlueLit = false;
                lights.EmergencyAccentLit = false;
                lights.EmergencyAccentSrgb = SrgbEmergencyWhite;
                return;
            }

            float hz = kind switch
            {
                EmergencyServiceKind.Police => 7.5f,
                EmergencyServiceKind.Ambulance => 6.0f,
                EmergencyServiceKind.Fire => 5.2f,
                _ => 6.0f
            };
            int step = (int)(MathF.Max(0f, clockSec) * hz);
            bool redPhase = (step & 1) == 0;
            lights.EmergencyRedLit = redPhase;
            lights.EmergencyBlueLit = !redPhase;
            lights.EmergencyAccentLit = (step % 4) == 1 || (step % 4) == 3;
            lights.EmergencyAccentSrgb = kind switch
            {
                EmergencyServiceKind.Ambulance => SrgbEmergencyWhite,
                EmergencyServiceKind.Fire => SrgbEmergencyAmber,
                _ => SrgbEmergencyWhite
            };
        }
    }

    public static class EngineDamageFxEvaluator
    {
        public const float LightSteamThresholdPct = 65f;
        public const float ThickSmokeThresholdPct = 35f;
        public const float FlameSparksThresholdPct = 10f;

        private static readonly Color ColLightSteam = new(0.76f, 0.78f, 0.81f, 0.62f);
        private static readonly Color ColThickSmoke = new(0.18f, 0.18f, 0.20f, 0.85f);
        private static readonly Color ColCriticalSoot = new(0.10f, 0.10f, 0.11f, 0.92f);
        private static readonly Color ColFlameSpark = new(1.00f, 0.48f, 0.08f, 0.96f);
        private static readonly Color ColHotEmber = new(1.00f, 0.84f, 0.24f, 0.96f);

        public static EngineDamageTier Classify(float healthPct)
        {
            if (healthPct < FlameSparksThresholdPct) return EngineDamageTier.FlameSparks;
            if (healthPct < ThickSmokeThresholdPct) return EngineDamageTier.ThickSmokeSputter;
            if (healthPct < LightSteamThresholdPct) return EngineDamageTier.LightSteam;
            return EngineDamageTier.Healthy;
        }

        public static float SmokeEmitRateHz(EngineDamageTier tier) => tier switch
        {
            EngineDamageTier.LightSteam => 4.0f,
            EngineDamageTier.ThickSmokeSputter => 9.0f,
            EngineDamageTier.FlameSparks => 13.0f,
            _ => 0f
        };

        public static float SparkEmitRateHz(EngineDamageTier tier) =>
            tier == EngineDamageTier.FlameSparks ? 14.0f : 0f;

        public static Color SmokeColorSrgb(EngineDamageTier tier) => tier switch
        {
            EngineDamageTier.LightSteam => ColLightSteam,
            EngineDamageTier.ThickSmokeSputter => ColThickSmoke,
            EngineDamageTier.FlameSparks => ColCriticalSoot,
            _ => Colors.Transparent
        };

        public static Color SparkColorSrgb(int phaseIndex) =>
            (phaseIndex & 1) == 0 ? ColFlameSpark : ColHotEmber;

        // Sputtering cough pulses under 35% engine health (intermittent power stutter + dark exhaust burst).
        public static bool IsSputtering(float healthPct, float clockSec)
        {
            if (healthPct >= ThickSmokeThresholdPct) return false;
            float severity = 1f - Math.Clamp(healthPct / ThickSmokeThresholdPct, 0f, 1f);
            float wave = MathF.Sin(clockSec * 9.5f) * 0.55f + MathF.Sin(clockSec * 16.3f) * 0.45f;
            return wave > (0.58f - severity * 0.28f);
        }
    }

    public static class VehicleDoorSwingSolver
    {
        public const float DefaultOpenAngleRad = 1.08f; // ~62 degrees outward swing
        public const float MaxOpenAngleRad = 1.22f;     // ~70 degrees physical stop
        private const float SwingStiffness = 56f;
        private const float SwingDamping = 12.5f;

        public static void TriggerEnterExitCue(
            ref VehicleDoorSwingState state, bool driverSide = true,
            float openAngleRad = DefaultOpenAngleRad, float holdSec = 0.55f)
        {
            float clamped = Math.Clamp(openAngleRad, 0.25f, MaxOpenAngleRad);
            if (driverSide)
            {
                state.DriverTargetRad = clamped;
                state.DriverHoldSec = MathF.Max(0.15f, holdSec);
                state.DriverAutoClose = true;
            }
            else
            {
                state.PassengerTargetRad = clamped;
                state.PassengerHoldSec = MathF.Max(0.15f, holdSec);
                state.PassengerAutoClose = true;
            }
        }

        public static void SetDoorOpen(ref VehicleDoorSwingState state, bool driverSide, bool open)
        {
            float target = open ? DefaultOpenAngleRad : 0f;
            if (driverSide) { state.DriverTargetRad = target; state.DriverAutoClose = false; state.DriverHoldSec = 0f; }
            else { state.PassengerTargetRad = target; state.PassengerAutoClose = false; state.PassengerHoldSec = 0f; }
        }

        public static void Step(ref VehicleDoorSwingState state, float dt)
        {
            float clampedDt = Math.Clamp(dt, 0f, 0.1f);
            if (clampedDt <= 0f) return;
            StepSingleDoor(ref state.DriverAngleRad, ref state.DriverVelRad, ref state.DriverTargetRad, ref state.DriverHoldSec, ref state.DriverAutoClose, clampedDt);
            StepSingleDoor(ref state.PassengerAngleRad, ref state.PassengerVelRad, ref state.PassengerTargetRad, ref state.PassengerHoldSec, ref state.PassengerAutoClose, clampedDt);
        }

        // Driver door sits on local +X (left), hinged at front A-pillar; swings OUTWARD toward +X via -angle around +Y.
        // Passenger door sits on local -X (right), hinged at front A-pillar; swings OUTWARD toward -X via +angle around +Y.
        public static void ComputeDoorPanelTransform(
            Vector3 vehicleOrigin, Basis vehicleBasis,
            bool driverSide, float swingAngleRad,
            float halfTrackX, float doorMidY, float frontHingeZ, float doorLengthM,
            out Vector3 hingeWorld, out Basis doorWorldBasis, out Vector3 panelCenterWorld)
        {
            float sideSign = driverSide ? 1f : -1f;
            float clampedAngle = Math.Clamp(swingAngleRad, 0f, MaxOpenAngleRad);
            var localHinge = new Vector3(sideSign * halfTrackX, doorMidY, frontHingeZ);
            var localDoorRot = Basis.FromEuler(new Vector3(0f, -sideSign * clampedAngle, 0f));
            var localCenterFromHinge = localDoorRot * new Vector3(0f, 0f, -doorLengthM * 0.5f);

            hingeWorld = vehicleOrigin + vehicleBasis * localHinge;
            doorWorldBasis = vehicleBasis * localDoorRot;
            panelCenterWorld = hingeWorld + vehicleBasis * localCenterFromHinge;
        }

        private static void StepSingleDoor(
            ref float angle, ref float vel, ref float target, ref float holdSec, ref bool autoClose, float dt)
        {
            if (autoClose && target > 0.05f && MathF.Abs(angle - target) < 0.08f)
            {
                holdSec -= dt;
                if (holdSec <= 0f) { target = 0f; autoClose = false; }
            }

            float acc = (target - angle) * SwingStiffness - vel * SwingDamping;
            vel += acc * dt;
            angle = Math.Clamp(angle + vel * dt, 0f, MaxOpenAngleRad);
            if (target <= 0.001f && angle < 0.006f && MathF.Abs(vel) < 0.02f)
            {
                angle = 0f;
                vel = 0f;
            }
        }
    }
}
