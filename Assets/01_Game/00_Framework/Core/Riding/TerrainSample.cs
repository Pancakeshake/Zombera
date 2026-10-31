// Terrain probe sample and the verdict the horse model consumes for one step.
namespace Zombera.Riding
{
    /// <summary>What the world knows about the ground under the horse's next step.</summary>
    public struct TerrainSample
    {
        /// <summary>Absolute slope in degrees along the heading; caller supplies the magnitude.</summary>
        public float SlopeDegrees;

        public float WaterDepth;
        public bool InsideBuilding;
        public bool TreeBlocked;
        public bool ObstacleBlocked;
        public bool GroundKnown;
    }

    /// <summary>First blocking feature found, in <see cref="TerrainRules" /> evaluation order.</summary>
    public enum BlockReason
    {
        None = 0,
        Slope = 1,
        Water = 2,
        Building = 3,
        Tree = 4,
        Obstacle = 5,
        NoGround = 6
    }

    /// <summary>Speed multiplier and block decision for one terrain sample.</summary>
    public struct TerrainVerdict
    {
        public float SpeedMultiplier;
        public bool Blocked;
        public BlockReason Reason;

        /// <summary>Open ground: full speed, no block. Useful as a default when no probe is available.</summary>
        public static readonly TerrainVerdict Open =
            new TerrainVerdict { SpeedMultiplier = 1f, Blocked = false, Reason = BlockReason.None };
    }
}
