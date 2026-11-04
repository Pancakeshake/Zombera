// FrameSnapshot.cs — one rendered moment: worker dots, job squares and the claim lines between them.
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal sealed class FrameSnapshot
    {
        public double T;
        public float Hour;
        public ThreatPosture Posture;
        public readonly List<WorkerDot> Workers = new();
        public readonly List<JobSquare> Jobs = new();
        public readonly List<ClaimLine> Claims = new();
    }

    internal sealed class WorkerDot
    {
        public string Name;
        public float X;
        public float Z;
        public string State;
    }

    internal sealed class JobSquare
    {
        public string Name;
        public float X;
        public float Z;
        public string Column;
        public JobState State;
        public float Progress;
    }

    internal sealed class ClaimLine
    {
        public float X0;
        public float Z0;
        public float X1;
        public float Z1;
    }
}
