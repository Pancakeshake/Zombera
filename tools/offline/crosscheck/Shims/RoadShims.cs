// Shims for the two road types the linked builders reference but that cannot be linked offline:
// RoadNetworkSettings is a ScriptableObject asset, and JunctionRecord lives in JunctionRegistry.cs,
// which also drags in the RoadKit prefab table. Names, values and members match the real definitions:
//   RoadNetworkSettings.cs:383-385  highwayWidth 12 / arterialWidth 9 / localWidth 6
//   RoadNetworkSettings.cs:231,253,299,301
//   JunctionRegistry.cs:6-36 (JunctionKind / JunctionRecord)
// Nothing else in this file is used by either builder.

using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Default-valued stand-in for the RoadNetworkSettings ScriptableObject asset.</summary>
    public sealed class RoadNetworkSettings
    {
        public float highwayWidth = 12f;
        public float arterialWidth = 9f;
        public float localWidth = 6f;
        public float surfaceLiftMeters = 0.05f;
        public float junctionStopLineOffsetMeters = 1.8f;
        public bool spawnProceduralSidewalkMeshes = true;
        public float proceduralSidewalkWidthMeters = 2f;

        public float ResolveWidthMeters(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => highwayWidth,
                RoadClass.Arterial => arterialWidth,
                _ => localWidth
            };
        }
    }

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

        public JunctionRecord(
            Vector2 positionXZ,
            JunctionKind kind,
            Vector2[] outwardDirs,
            float roadWidthMeters = 0f)
        {
            PositionXZ = positionXZ;
            Kind = kind;
            OutwardDirs = outwardDirs;
            RoadWidthMeters = roadWidthMeters;
        }

        public JunctionRecord WithRoadWidth(float roadWidthMeters) =>
            new(PositionXZ, Kind, OutwardDirs, roadWidthMeters);
    }
}
