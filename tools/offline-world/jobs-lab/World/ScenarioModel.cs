// ScenarioModel.cs — the JSON shape of one jobs-lab scenario: setup, timed steps, expected assertions.
using System.Collections.Generic;

namespace Zombera.JobsLab.World
{
    internal sealed class ScenarioModel
    {
        public string Name { get; set; }
        public bool ExpectFail { get; set; }
        public string Description { get; set; }

        // Lab seconds per step, and the wall-clock cap for the run.
        public float DtSeconds { get; set; } = 0.5f;
        public float MaxSeconds { get; set; } = 120f;

        public float StartHour { get; set; } = 12f;
        public int StartDay { get; set; } = 1;
        public string DefaultSchedule { get; set; } = "any";
        public bool QuietHours { get; set; }
        public bool StopWhenAllDone { get; set; }

        public string Leader { get; set; }
        public AnchorSpec Base { get; set; }
        public List<WallSpec> Walls { get; set; } = new();
        public List<WorkerSpec> Workers { get; set; } = new();
        public List<JobSpecModel> Jobs { get; set; } = new();
        public List<StepSpec> Steps { get; set; } = new();
        public List<AssertSpec> Assertions { get; set; } = new();
        public RoundTripSpec RoundTrip { get; set; }

        // Optional real Inventory setup for haul/scavenge scenarios.
        public InventorySpec Inventory { get; set; }
    }

    internal sealed class AnchorSpec
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float Radius { get; set; }
    }

    internal sealed class WallSpec
    {
        public float X0 { get; set; }
        public float Z0 { get; set; }
        public float X1 { get; set; }
        public float Z1 { get; set; }

        // "block" makes a crossed job unreachable; "detour" lengthens the path around the nearest corner.
        public string Mode { get; set; } = "block";
    }

    internal sealed class WorkerSpec
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string SaveKey { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public bool Leader { get; set; }

        // Ten values in JobColumns order; any column left absent stays Off.
        public int[] Priorities { get; set; }
        public Dictionary<string, int> Skills { get; set; } = new();
        public List<string> Columns { get; set; }

        // A legacy six-column 1-9 row: migrates through JobSaveMigration before the run.
        public int[] LegacyPriorities { get; set; }
        public string[] LegacyNames { get; set; }

        public string Leash { get; set; } = "Anywhere";
        public string Schedule { get; set; }
        public int[] ScheduleSlots { get; set; }
        public float StartFatigue { get; set; }
        public bool Sleeping { get; set; }

        // Inventory carry limit for this member's bag (kg).
        public float CarryKg { get; set; } = 45f;
    }

    internal sealed class JobSpecModel
    {
        public string Name { get; set; }
        public string TypeId { get; set; }
        public string ColumnId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float RectX { get; set; }
        public float RectZ { get; set; }
        public float Radius { get; set; } = 1.5f;
        public float WorkAmount { get; set; } = 30f;
        public int MinLevel { get; set; }
        public int MaxWorkers { get; set; } = 1;
        public string Noise { get; set; } = "Normal";
        public bool Outdoor { get; set; }
        public bool Repeat { get; set; }
        public int Bias { get; set; }
        public string OwnerKind { get; set; } = "None";
        public long OwnerId { get; set; }
        public string StationId { get; set; }
        public List<CellSpec> Cells { get; set; }

        // Standing-watch authoring: guard facing (degrees) and patrol route closure; Cells are waypoints.
        public float Facing { get; set; }
        public bool Closed { get; set; }

        // Haul parameters (encoded into JobSpec.RequiredItems by HaulJobArgs.CreateJob).
        public string DefId { get; set; }
        public int Quantity { get; set; }
        public string SourceStore { get; set; }
        public string DestinationStore { get; set; }
        public string FilterTag { get; set; }

        public bool IsStanding => Repeat && WorkAmount <= 0f;
    }

    internal sealed class CellSpec
    {
        public float X { get; set; }
        public float Z { get; set; }

        // Patrol waypoint dwell; a landscape cell ignores it.
        public float Dwell { get; set; } = 5f;
    }

    internal sealed class StepSpec
    {
        public float AtSeconds { get; set; }
        public string Kind { get; set; }
        public string Worker { get; set; }
        public string Job { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public string Posture { get; set; }
        public string Awareness { get; set; }
        public string Reason { get; set; }
        public float Hours { get; set; }
        public float Value { get; set; }
        public bool Flag { get; set; }
    }

    internal sealed class RoundTripSpec
    {
        public float CaptureAtSeconds { get; set; }
    }

    internal sealed class AssertSpec
    {
        public string Kind { get; set; }
        public string Worker { get; set; }
        public string Job { get; set; }
        public string[] Jobs { get; set; }
        public string Key { get; set; }
        public string State { get; set; }
        public string Posture { get; set; }
        public double? Value { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public int? Count { get; set; }
        public double? AtSeconds { get; set; }
        public double? FromSeconds { get; set; }
        public double? ToSeconds { get; set; }
        public double? FromHour { get; set; }
        public double? ToHour { get; set; }
    }

    internal sealed class AssertResult
    {
        public string Kind;
        public string Args;
        public bool Pass;
        public string Measured;

        public override string ToString() =>
            (Pass ? "PASS " : "FAIL ") + Kind + "(" + Args + ")" + (Measured == null ? "" : " measured=" + Measured);
    }
}
