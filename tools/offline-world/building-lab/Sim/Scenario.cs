// Scenario.cs — the wire shape of a building-lab scenario. Pure DTOs: nothing here runs a simulation.
using System.Collections.Generic;

namespace Zombera.BuildingLab.Sim
{
    public static class ScenarioKinds
    {
        public const string PlacementHeatmap = "placement-heatmap";
        public const string PadBands = "pad-bands";
        public const string ConstructionBuilders = "construction-builders";
        public const string InterruptRefund = "interrupt-refund";
        public const string BreachDoor = "breach-door";
        public const string TileSave = "tile-save";
        public const string RaidCurves = "raid-curves";
        public const string Siege = "siege";
        public const string LegacySelection = "legacy-selection";

        public static bool IsKnown(string kind)
        {
            switch (kind)
            {
                case PlacementHeatmap:
                case PadBands:
                case ConstructionBuilders:
                case InterruptRefund:
                case BreachDoor:
                case TileSave:
                case RaidCurves:
                case Siege:
                case LegacySelection:
                    return true;
                default:
                    return false;
            }
        }
    }

    public sealed class LabScenario
    {
        public string Name = "scenario";
        public string Kind = "";
        public int Seed = 1;
        public bool ExpectFail;
        public string Note = "";
        public PlacementDef Placement = new PlacementDef();
        public ConstructionDef Construction = new ConstructionDef();
        public BreachDef Breach = new BreachDef();
        public RaidDef Raid = new RaidDef();
        public SiegeDef Siege = new SiegeDef();
        public LegacyDef Legacy = new LegacyDef();
        public List<AssertionDef> Assertions = new List<AssertionDef>();
    }

    public sealed class PlacementDef
    {
        public string TerrainRepoRoot = "A:\\Zombera";
        public float OriginX;
        public float OriginZ;
        public float WindowMeters = 600f;
        public float StepMeters = 3f;
        public float YawDegrees;
    }

    public sealed class ConstructionDef
    {
        public string PieceId = "wall";
        public int Tier = 1;
        public List<int> Workers = new List<int> { 1, 2, 3, 4 };
        public int Level;
        public int MaxLevel = 20;
        public float Fatigue = 1f;
        public float RealSecondsPerGameMinute = 0.8333333333f;
        public float FrameEverySeconds = 2f;
        public float LimitSeconds = 30f;
    }

    public sealed class BreachDef
    {
        public string BarricadePieceId = "door_barricade";
        public int BarricadeTier = 1;
        public float DoorHp = 200f;
        public int Attackers = 8;
        public float DamagePerSecond = 5f;
        public float FrameEverySeconds = 1f;
    }

    public sealed class RaidDef
    {
        public List<float> Heats = new List<float> { 0f, 60f, 120f, 300f, 600f };
        public List<float> BaseValues = new List<float> { 0f, 500f, 2000f, 6000f };
        public List<float> RuralDistances = new List<float> { 0f, 750f, 1500f };
        public List<bool> Nights = new List<bool> { true, false };
        public int Turned = 40;
        public float UrbanZombiesNear = 20f;
        public List<float> SweepHeats = new List<float>();
        public List<float> SweepValues = new List<float>();
    }

    public sealed class SiegeDef
    {
        public string PieceId = "wall";
        public List<int> WallTiers = new List<int> { 1, 1, 2, 2, 3, 3, 4, 4 };
        public int Traps = 2;
        public int Raiders = 24;
        public float ArrivalDistanceMetres = 300f;
        public float SpeedMetresPerHour = 100f;
        public float DamagePerRaiderHour = 8f;
        public float TrapKillsPerHour = 4f;
        public float TowerKillsPerHour;
        public float ApproachAngleDegrees;
        public float Hours = 12f;
        public int Seed = 7;
        public float KillJitter;
        public string Tamper = "none";
    }

    public sealed class LegacyDef
    {
        public int ChunkObjects = 158;
        public int PlayerPieces = 12;
    }

    /// <summary>One expected value. Exactly one comparator is used unless it is a min/max band.</summary>
    public sealed class AssertionDef
    {
        public string Metric = "";
        public string Text;
        public double? EqualsValue;
        public double? Approx;
        public double Tol = 1e-4;
        public double? Min;
        public double? Max;
        public double? AtLeast;
        public double? AtMost;
        public string Detail = "";

        public bool IsText => Text != null;

        public bool IsBand => Min.HasValue || Max.HasValue;
    }

    public sealed class Metric
    {
        public readonly string Key;
        public readonly string Value;

        public Metric(string key, string value)
        {
            Key = key;
            Value = value;
        }
    }

    public sealed class AssertionResult
    {
        public string Metric;
        public string Expected;
        public bool Pass;
        public string Measured;
        public string Detail;
    }

    public sealed class LabRunResult
    {
        public string Name;
        public bool ExpectFail;
        public bool Verdict;
        public int Passed;
        public int Failed;
        public List<AssertionResult> Assertions = new List<AssertionResult>();
        public List<Metric> Metrics = new List<Metric>();
        public List<string> Timeline = new List<string>();
        public List<LabFrame> Frames = new List<LabFrame>();
        public List<string> FramePaths = new List<string>();
    }

    /// <summary>A frame is data plus a renderer kind; Program writes it through the linked PngWriter.</summary>
    public sealed class LabFrame
    {
        public readonly string Kind;
        public readonly object Payload;

        public LabFrame(string kind, object payload)
        {
            Kind = kind;
            Payload = payload;
        }
    }
}
