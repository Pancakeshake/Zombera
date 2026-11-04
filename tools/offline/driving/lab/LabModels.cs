// Shared lab data shapes: presets, per-course result rows and trace points.
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Zombera.Driving;

namespace Zombera.DrivingLab
{
    internal sealed class Preset
    {
        public Preset(string name, VehicleTuning tuning)
        {
            Name = name;
            Tuning = tuning;
        }

        public string Name { get; }

        public VehicleTuning Tuning { get; }
    }

    internal static class LabConfig
    {
        public static readonly DrivingTuning Driving = new DrivingTuning();

        public static readonly int[] Levels = { 1, 50, 100 };

        public static Preset[] Presets()
        {
            return new[]
            {
                new Preset("sedan", VehicleTuning.Sedan()),
                new Preset("jeep", VehicleTuning.Jeep()),
                new Preset("interceptor", VehicleTuning.Interceptor())
            };
        }
    }

    internal sealed class TracePoint
    {
        public TracePoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }

        public double Y { get; }
    }

    internal sealed class CourseRun
    {
        public string Course { get; set; } = string.Empty;

        public string Preset { get; set; } = string.Empty;

        public int Level { get; set; }

        public double Primary { get; set; }

        public double Secondary { get; set; }

        public bool PrimaryAvailable { get; set; } = true;

        public string PrimaryLabel { get; set; } = string.Empty;

        public string SecondaryLabel { get; set; } = string.Empty;

        [JsonIgnore]
        public List<TracePoint> Trace { get; set; } = new List<TracePoint>();
    }

    internal sealed class XpRun
    {
        public string Preset { get; set; } = string.Empty;

        public int Level { get; set; }

        public double KmTo10 { get; set; }

        public double KmTo25 { get; set; }

        public double KmTo50 { get; set; }

        public double KmTo100 { get; set; }

        [JsonIgnore]
        public List<TracePoint> Trace { get; set; } = new List<TracePoint>();
    }

    internal sealed class LabData
    {
        public string GeneratedBy { get; set; } = "tools/offline/driving/lab";

        public string FixedStep { get; set; } = "0.02";

        public List<CourseRun> Runs { get; set; } = new List<CourseRun>();

        public List<XpRun> XpRuns { get; set; } = new List<XpRun>();
    }
}
