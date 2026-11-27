using UnityEngine;

namespace Zombera.World.Roads
{
    public enum JunctionKind : byte
    {
        Corner = 0,
        T = 1,
        X = 2
    }

    public readonly struct JunctionRecord
    {
        public Vector2 PositionXZ { get; }
        public JunctionKind Kind { get; }
        public Vector2[] OutwardDirs { get; }
        public float RoadWidthMeters { get; }
        public JunctionArm[] Arms { get; }
        public float[] ArmHalfWidths { get; }
        public float[] ArmReaches { get; }
        public bool IsHighwayMouth { get; }
        public bool ReachAlongOutward { get; }

        public JunctionRecord(
            Vector2 positionXZ,
            JunctionKind kind,
            Vector2[] outwardDirs,
            float roadWidthMeters = 0f,
            JunctionArm[] arms = null,
            float[] armHalfWidths = null,
            float[] armReaches = null,
            bool isHighwayMouth = false,
            bool reachAlongOutward = false)
        {
            PositionXZ = positionXZ;
            Kind = kind;
            OutwardDirs = outwardDirs;
            RoadWidthMeters = roadWidthMeters;
            Arms = arms;
            ArmHalfWidths = armHalfWidths;
            ArmReaches = armReaches;
            IsHighwayMouth = isHighwayMouth;
            ReachAlongOutward = reachAlongOutward;
        }

        public bool HasTerminalJoin
        {
            get
            {
                if (Arms == null)
                    return false;
                for (var i = 0; i < Arms.Length; i++)
                {
                    if (Arms[i].TerminalJoin)
                        return true;
                }

                return false;
            }
        }

        public bool IsHighwayArm(int index) =>
            Arms != null && index >= 0 && index < Arms.Length && Arms[index].TerminalJoin;

        public JunctionRecord WithRoadWidth(float roadWidthMeters) =>
            new(PositionXZ, Kind, OutwardDirs, roadWidthMeters, Arms, ArmHalfWidths, ArmReaches,
                IsHighwayMouth, ReachAlongOutward);
    }
}
