// GodotTraversalAndVehicleModsSystem.SelfTest.cs — Isolated zero-GPU headless self-tests for G51
// covering Fence Vault arc/stamina/XP, Broken-Window glass risk, Ladder vertical climb,
// Hotwire low-skill alarm vs high-skill unlock, Weld-On Armor mitigation/ram bonus, Rider IK,
// non-inverted Suspension pitch/roll sign, progressive Engine Damage tiers, Lightbars/signals,
// and A-pillar hinged Door swing enter/exit cues.
using Godot;
using Zombera.Core;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTraversalAndVehicleModsSystem
    {
        private sealed class FixedRandomSource : IRandomSource
        {
            private readonly float _value;
            public FixedRandomSource(float value) => _value = value;
            public float NextFloat01() => _value;
        }

        public TraversalVehiclesSelfTestResult RunHeadlessSelfTest()
        {
            bool vaultOk = VerifyFenceVault();
            bool windowClimbOk = VerifyBrokenWindowClimb();
            bool ladderOk = VerifyLadderClimb();
            bool hotwireOk = VerifyHotwireMinigame();
            bool weldArmorOk = VerifyWeldOnArmor();
            bool riderIkOk = VerifyRiderIkPose();
            bool suspensionSignOk = GodotExtendedVehiclesSystem.VerifySuspensionSign();
            bool damageTiersOk = VerifyVehicleDamageProgression();
            bool lightbarsOk = VerifyVehicleLightbarsAndSignals();
            bool doorAnimOk = VerifyVehicleDoorSwingCue();

            bool ok = vaultOk && windowClimbOk && ladderOk && hotwireOk && weldArmorOk && riderIkOk
                && suspensionSignOk && damageTiersOk && lightbarsOk && doorAnimOk;

            return new TraversalVehiclesSelfTestResult(
                ok, vaultOk, windowClimbOk, ladderOk, hotwireOk, weldArmorOk, riderIkOk,
                suspensionSignOk, damageTiersOk, lightbarsOk, doorAnimOk);
        }

        private static bool VerifyFenceVault()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var sideA = new Vector3(0f, 0f, 0f);
            var sideB = new Vector3(2.2f, 0f, 0f);
            sim.RegisterFenceVault(sideA, sideB, heightM: 1.2f);

            bool started = sim.TryStartTraversal(
                "u_vault", new Vector3(0.2f, 0f, 0f), Vector3.Right, 50f,
                out var st, out float staminaSpent, out float xpAwarded, out _, agilityLevel: 50);
            if (!started || st == null) return false;

            sim.Tick(st.DurationSec * 0.5f, Vector3.Zero);
            float peakY = st.CurrentPos.Y;
            sim.Tick(st.DurationSec * 0.6f, Vector3.Zero);
            bool landedAtB = st.Completed && st.CurrentPos.DistanceTo(sideB) < 0.05f;

            return staminaSpent > 5f && xpAwarded >= 2.5f && peakY > 0.8f && landedAtB && sim.ActiveTraversalCount == 0;
        }

        private static bool VerifyBrokenWindowClimb()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var win = sim.RegisterBrokenWindow(new Vector3(10f, 0f, 0f), new Vector3(11.6f, 0f, 0f), hasGlassRisk: true);

            bool riskStarted = sim.TryStartTraversal(
                "u_win1", new Vector3(10.1f, 0f, 0f), Vector3.Right, 50f,
                out var st1, out _, out _, out bool glassCutRisk, agilityLevel: 20, forceGlassCutCheck: true);
            if (!riskStarted || !glassCutRisk) return false;
            sim.Tick(st1.DurationSec + 0.1f, Vector3.Zero);

            bool cleared = sim.ClearWindowGlass(win.LinkId);
            bool safeStarted = sim.TryStartTraversal(
                "u_win2", new Vector3(10.1f, 0f, 0f), Vector3.Right, 50f,
                out var st2, out _, out _, out bool glassCutAfterClear, agilityLevel: 20, forceGlassCutCheck: true);
            if (!safeStarted || !cleared || glassCutAfterClear) return false;
            sim.Tick(st2.DurationSec + 0.1f, Vector3.Zero);

            return st1.Completed && st2.Completed && st1.DurationSec >= 0.65f;
        }

        private static bool VerifyLadderClimb()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            const float ladderHeight = 3.6f;
            var basePos = new Vector3(20f, 0f, 0f);
            sim.RegisterLadder(basePos, ladderHeight);

            bool started = sim.TryStartTraversal(
                "u_ladder", basePos + new Vector3(0.3f, 0f, 0f), Vector3.Forward, 60f,
                out var st, out _, out float xp, out _);
            if (!started || st == null) return false;

            float expectedSec = ladderHeight / LadderClimbSpeedMps;
            sim.Tick(expectedSec * 0.5f, basePos);
            float midY = st.CurrentPos.Y;
            sim.Tick(expectedSec * 0.6f, basePos);
            float topY = st.CurrentPos.Y;

            return Mathf.Abs(st.DurationSec - expectedSec) < 0.05f
                && midY > 1.5f && midY < 2.2f
                && Mathf.Abs(topY - ladderHeight) < 0.05f
                && st.Completed && xp > 0f;
        }

        private static bool VerifyHotwireMinigame()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var pos = new Vector3(5f, 0f, -4f);
            sim.RegisterVehicle("v_low", pos, isLocked: true, hasKey: false);
            sim.RegisterVehicle("v_high", pos, isLocked: true, hasKey: false);

            var lowRes = sim.BeginHotwire("v_low", mechanicsSkill: 1, pos, new FixedRandomSource(0.05f));
            var highRes = sim.BeginHotwire("v_high", mechanicsSkill: 95, pos, new FixedRandomSource(0.40f));

            sim.TryGetVehicle("v_low", out var vLow);
            sim.TryGetVehicle("v_high", out var vHigh);
            bool alarmCheck = lowRes.AlarmTriggered && vLow.AlarmTriggered && !highRes.AlarmTriggered && highRes.Seconds < lowRes.Seconds;

            sim.Tick(highRes.Seconds + 0.25f, pos);
            bool unlockedCheck = !vHigh.IsLocked && vHigh.EngineUnlocked && vHigh.HotwireProgress >= 0.99f;

            return alarmCheck && unlockedCheck;
        }

        private static bool VerifyWeldOnArmor()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            sim.RegisterVehicle("v_armored", Vector3.Zero, isLocked: false, hasKey: true);
            int scrap = 12;

            bool b1 = sim.WeldArmorPlate("v_armored", VehicleArmorSlot.FrontRamBumper, ref scrap, 30);
            bool b2 = sim.WeldArmorPlate("v_armored", VehicleArmorSlot.DoorPlates, ref scrap, 30);
            bool b3 = sim.WeldArmorPlate("v_armored", VehicleArmorSlot.WindshieldBars, ref scrap, 30);
            bool b4 = sim.WeldArmorPlate("v_armored", VehicleArmorSlot.RoofCage, ref scrap, 30);
            bool dupRejected = !sim.WeldArmorPlate("v_armored", VehicleArmorSlot.DoorPlates, ref scrap, 30);

            sim.TryGetVehicle("v_armored", out var v);
            float mitigated = sim.ApplyVehicleIncomingDamage("v_armored", 100f);
            float ramBoosted = sim.ComputeVehicleRamDamage("v_armored", 100f);

            return b1 && b2 && b3 && b4 && dupRejected && scrap == 2
                && v.AddedWeightKg >= 150f && mitigated <= 45.1f && ramBoosted >= 160f;
        }

        private static bool VerifyRiderIkPose()
        {
            var leftTurn = ComputeRiderIkPose(steerAngleRad: -0.65f, throttle: 0.7f);
            var rightTurn = ComputeRiderIkPose(steerAngleRad: 0.65f, throttle: 0.7f);

            // Clockwise right turn (+steer) raises left hand and lowers right hand; left turn (-steer) is opposite.
            bool handsMirrored = rightTurn.LeftHandWheelTarget.Y > leftTurn.LeftHandWheelTarget.Y + 0.08f
                && leftTurn.RightHandWheelTarget.Y > rightTurn.RightHandWheelTarget.Y + 0.08f;
            bool headFollowsTurn = leftTurn.HeadLookTarget.X < rightTurn.HeadLookTarget.X - 1.5f;
            float handSpan = leftTurn.LeftHandWheelTarget.DistanceTo(leftTurn.RightHandWheelTarget);
            bool spanValid = Mathf.Abs(handSpan - SteeringWheelRadiusM * 2f) < 0.01f;

            return handsMirrored && headFollowsTurn && spanValid;
        }

        private static bool VerifyVehicleDamageProgression()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var v = sim.RegisterVehicle("v_dmg", Vector3.Zero, isLocked: false, hasKey: true, engineHealthPct: 100f);
            bool healthy = v.DamageTier == EngineDamageTier.Healthy;

            sim.ApplyVehicleIncomingDamage("v_dmg", 80f); // -> 60% (< 65% light steam)
            bool steam = v.DamageTier == EngineDamageTier.LightSteam;

            sim.ApplyVehicleIncomingDamage("v_dmg", 70f); // -> 25% (< 35% dark smoke + sputter)
            bool darkSmoke = v.DamageTier == EngineDamageTier.ThickSmokeSputter;

            sim.SetVehicleEngineHealth("v_dmg", 6f);      // -> 6% (< 10% flame sparks)
            bool flame = v.DamageTier == EngineDamageTier.FlameSparks;

            return healthy && steam && darkSmoke && flame && GodotExtendedVehiclesSystem.VerifyEngineDamageTiers();
        }

        private static bool VerifyVehicleLightbarsAndSignals()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var pol = sim.RegisterVehicle("v_pol", Vector3.Zero, isLocked: false, hasKey: true, emergencyKind: EmergencyServiceKind.Police);
            sim.SetVehicleSiren("v_pol", true);
            pol.IsBraking = true;
            pol.SteerInput = 0.7f;

            bool sawRed = false, sawBlue = false, sawBrake = false, sawLeftBlink = false;
            for (int i = 0; i < 16; i++)
            {
                sim.Tick(0.06f, Vector3.Zero);
                if (pol.Lights.EmergencyRedLit && !pol.Lights.EmergencyBlueLit) sawRed = true;
                if (pol.Lights.EmergencyBlueLit && !pol.Lights.EmergencyRedLit) sawBlue = true;
                sawBrake |= pol.Lights.BrakeLightsOn;
                sawLeftBlink |= pol.Lights.LeftBlinkerLit && !pol.Lights.RightBlinkerLit;
            }
            return sawRed && sawBlue && sawBrake && sawLeftBlink && GodotExtendedVehiclesSystem.VerifyLightbarsAndSignals();
        }

        private static bool VerifyVehicleDoorSwingCue()
        {
            var sim = new GodotTraversalAndVehicleModsSystem();
            var v = sim.RegisterVehicle("v_door", Vector3.Zero, isLocked: false, hasKey: true);
            if (!sim.TriggerVehicleDoorSwing("v_door", driverSide: true)) return false;

            float peakAngle = 0f;
            for (int i = 0; i < 30; i++)
            {
                sim.Tick(0.03f, Vector3.Zero);
                if (v.Doors.DriverAngleRad > peakAngle) peakAngle = v.Doors.DriverAngleRad;
            }
            for (int i = 0; i < 55; i++)
                sim.Tick(0.04f, Vector3.Zero);

            return peakAngle >= 0.90f && v.Doors.DriverAngleRad <= 0.03f && GodotExtendedVehiclesSystem.VerifyDoorSwingAnimation();
        }
    }
}
