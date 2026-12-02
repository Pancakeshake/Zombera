// GodotTraversalVehicleModels.cs — G51 data models for fence vaulting, broken-window & ladder
// traversal, Tier-1 vehicle hotwiring minigame, weld-on vehicle armor plates, driver IK poses,
// and vehicle feel state (suspension, lights/blinkers/lightbars, damage smoke/sparks, door swing, trunk loot).
using System;
using Godot;
using Zombera.Driving;

namespace Zombera.GodotSpike
{
    public enum TraversalLinkKind : byte
    {
        FenceVault = 0,
        BrokenWindowClimb = 1,
        LadderClimb = 2
    }

    public sealed class TraversalLink
    {
        public long LinkId;
        public TraversalLinkKind Kind;
        public Vector3 Start;           // Side A (or ladder bottom)
        public Vector3 End;             // Side B (or ladder roof top)
        public float HeightM = 1.15f;
        public float StaminaCost = 10f;
        public float SpeedMultiplier = 1.0f;
        public bool HasGlassShardRisk;  // True for un-cleared G31 smashed windows
        public float AthleticsXpYield = 3.0f;

        public Vector3 Midpoint => (Start + End) * 0.5f;
    }

    public sealed class ActiveTraversalState
    {
        public string UnitId = "player";
        public TraversalLink Link;
        public Vector3 FromPos;
        public Vector3 ToPos;
        public Vector3 CurrentPos;
        public float DurationSec;
        public float ElapsedSec;
        public bool GlassCutOccurred;

        public float Progress01 => DurationSec > 0.001f
            ? Mathf.Clamp(ElapsedSec / DurationSec, 0f, 1f)
            : 1f;

        public bool Completed => ElapsedSec >= DurationSec;
    }

    [Flags]
    public enum VehicleArmorSlot : byte
    {
        None = 0,
        FrontRamBumper = 1 << 0,
        DoorPlates = 1 << 1,
        WindshieldBars = 1 << 2,
        RoofCage = 1 << 3
    }

    public sealed class VehicleHotwireState
    {
        public string VehicleId = string.Empty;
        public Vector3 Position;
        public float YawRad;
        public bool IsLocked = true;
        public bool HasKey;
        public bool EngineUnlocked;
        public float HotwireProgress;       // 0..1
        public bool AlarmTriggered;
        public int MechanicsSkill = 1;
        public float HotwireDurationSec;
        public float LastAlarmChance;
        public VehicleArmorSlot InstalledArmor;
        public float AddedWeightKg;
        public float IncomingDamageMultiplier = 1.0f;
        public float RamDamageMultiplier = 1.0f;
        public readonly HotwireSession Session = new();

        // Live vehicle feel, damage FX, lights, trunk loot & door swing state (zero-alloc structs).
        public float EngineHealthPct = 100f;
        public bool HasTrunkLoot = true;
        public EmergencyServiceKind EmergencyKind = EmergencyServiceKind.None;
        public bool SirenOn;
        public bool HeadlightsOn = true;
        public bool IsBraking;
        public float SpeedMps;
        public float SteerInput;
        public float SmokeEmitAccum;
        public float SparkEmitAccum;
        public VehicleSuspensionState Suspension;
        public VehicleLightingState Lights;
        public VehicleDoorSwingState Doors;

        public EngineDamageTier DamageTier => EngineDamageFxEvaluator.Classify(EngineHealthPct);

        public int ArmorSlotCount()
        {
            int count = 0;
            byte bits = (byte)InstalledArmor;
            for (int i = 0; i < 4; i++)
                if ((bits & (1 << i)) != 0) count++;
            return count;
        }
    }

    public readonly struct RiderIkPoseDescriptor
    {
        public readonly Vector3 LeftHandWheelTarget;
        public readonly Vector3 RightHandWheelTarget;
        public readonly Vector3 HeadLookTarget;
        public readonly Vector3 SeatAnchorOffset;
        public readonly float SteeringWheelAngleRad;
        public readonly float SpineLeanRad;

        public RiderIkPoseDescriptor(
            Vector3 leftHandWheelTarget,
            Vector3 rightHandWheelTarget,
            Vector3 headLookTarget,
            Vector3 seatAnchorOffset,
            float steeringWheelAngleRad,
            float spineLeanRad)
        {
            LeftHandWheelTarget = leftHandWheelTarget;
            RightHandWheelTarget = rightHandWheelTarget;
            HeadLookTarget = headLookTarget;
            SeatAnchorOffset = seatAnchorOffset;
            SteeringWheelAngleRad = steeringWheelAngleRad;
            SpineLeanRad = spineLeanRad;
        }
    }

    public static class VehicleArmorCatalog
    {
        public static int ScrapCost(VehicleArmorSlot slot) => slot switch
        {
            VehicleArmorSlot.FrontRamBumper => 3,
            VehicleArmorSlot.DoorPlates => 2,
            VehicleArmorSlot.WindshieldBars => 2,
            VehicleArmorSlot.RoofCage => 3,
            _ => 0
        };

        public static float WeightKg(VehicleArmorSlot slot) => slot switch
        {
            VehicleArmorSlot.FrontRamBumper => 55f,
            VehicleArmorSlot.DoorPlates => 42f,
            VehicleArmorSlot.WindshieldBars => 28f,
            VehicleArmorSlot.RoofCage => 48f,
            _ => 0f
        };

        public static Vector3 LocalOffset(VehicleArmorSlot slot) => slot switch
        {
            VehicleArmorSlot.FrontRamBumper => new Vector3(0f, 0.55f, 2.25f),
            VehicleArmorSlot.DoorPlates => new Vector3(0f, 0.95f, 0.15f),
            VehicleArmorSlot.WindshieldBars => new Vector3(0f, 1.38f, 0.95f),
            VehicleArmorSlot.RoofCage => new Vector3(0f, 1.82f, -0.10f),
            _ => Vector3.Zero
        };

        public static Vector3 PlateScale(VehicleArmorSlot slot) => slot switch
        {
            VehicleArmorSlot.FrontRamBumper => new Vector3(1.85f, 0.45f, 0.32f),
            VehicleArmorSlot.DoorPlates => new Vector3(1.92f, 0.58f, 1.55f),
            VehicleArmorSlot.WindshieldBars => new Vector3(1.52f, 0.42f, 0.14f),
            VehicleArmorSlot.RoofCage => new Vector3(1.58f, 0.16f, 2.05f),
            _ => Vector3.One
        };

        public static Color PlateColor(VehicleArmorSlot slot) => slot switch
        {
            VehicleArmorSlot.FrontRamBumper => new Color(0.28f, 0.27f, 0.25f),
            VehicleArmorSlot.DoorPlates => new Color(0.32f, 0.34f, 0.36f),
            VehicleArmorSlot.WindshieldBars => new Color(0.22f, 0.24f, 0.26f),
            VehicleArmorSlot.RoofCage => new Color(0.30f, 0.28f, 0.24f),
            _ => new Color(0.30f, 0.30f, 0.30f)
        };
    }

    public readonly struct TraversalVehiclesSelfTestResult
    {
        public readonly bool Ok;
        public readonly bool VaultOk;
        public readonly bool WindowClimbOk;
        public readonly bool LadderOk;
        public readonly bool HotwireOk;
        public readonly bool WeldArmorOk;
        public readonly bool RiderIkOk;
        public readonly bool SuspensionSignOk;
        public readonly bool DamageTiersOk;
        public readonly bool LightbarsOk;
        public readonly bool DoorAnimOk;

        public TraversalVehiclesSelfTestResult(
            bool ok, bool vaultOk, bool windowClimbOk, bool ladderOk,
            bool hotwireOk, bool weldArmorOk, bool riderIkOk,
            bool suspensionSignOk = true, bool damageTiersOk = true,
            bool lightbarsOk = true, bool doorAnimOk = true)
        {
            Ok = ok;
            VaultOk = vaultOk;
            WindowClimbOk = windowClimbOk;
            LadderOk = ladderOk;
            HotwireOk = hotwireOk;
            WeldArmorOk = weldArmorOk;
            RiderIkOk = riderIkOk;
            SuspensionSignOk = suspensionSignOk;
            DamageTiersOk = damageTiersOk;
            LightbarsOk = lightbarsOk;
            DoorAnimOk = doorAnimOk;
        }

        public string FormatSmokeLine() =>
            $"[TraversalVehicles] SelfTest={(Ok ? "PASS" : "FAIL")} VaultOk={VaultOk} " +
            $"WindowClimbOk={WindowClimbOk} LadderOk={LadderOk} HotwireOk={HotwireOk} " +
            $"WeldArmorOk={WeldArmorOk} RiderIkOk={RiderIkOk} " +
            $"SuspensionSignOk={SuspensionSignOk} DamageTiersOk={DamageTiersOk} " +
            $"LightbarsOk={LightbarsOk} DoorAnimOk={DoorAnimOk}";
    }
}
