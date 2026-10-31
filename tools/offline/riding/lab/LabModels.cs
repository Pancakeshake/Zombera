// Shared lab data shapes: levels, scenario rows, invariant verdicts and the top-level summary.
using System.Collections.Generic;

namespace Zombera.RidingLab
{
    internal static class LabConfig
    {
        public static readonly int[] Levels = { 1, 50, 100 };

        public const float FixedStep = 0.02f;
        public const float LanceRadius = 0.4f;
        public const float LanceTipRight = 0.6f;
        public const float LanceTipForward = 3.2f;
        public const float LancePassStartZ = -10f;
        public const float LancePassEndZ = 6f;
        public const float LanceTunnellingTargetX = 0.6f;
        public const float LanceTunnellingTargetZ = 0f;
        public const int CrashRolls = 10000;
        public const double CrashRateTolerance = 0.015;
    }

    internal sealed class InvariantResult
    {
        public string Name { get; set; } = string.Empty;

        public bool Passed { get; set; }

        public string Detail { get; set; } = string.Empty;
    }

    internal sealed class ScenarioResult
    {
        public string Name { get; set; } = string.Empty;

        public int Level { get; set; }

        public Dictionary<string, double> Values { get; set; } = new Dictionary<string, double>();

        public List<double> HitOffsets { get; set; } = new List<double>();

        public List<InvariantResult> Invariants { get; set; } = new List<InvariantResult>();
    }

    internal sealed class LabData
    {
        public string GeneratedBy { get; set; } = "tools/offline/riding/lab";

        public string FixedStep { get; set; } = "0.02";

        public bool Control { get; set; }

        public int Passed { get; set; }

        public int Failed { get; set; }

        public List<ScenarioResult> Scenarios { get; set; } = new List<ScenarioResult>();
    }
}
