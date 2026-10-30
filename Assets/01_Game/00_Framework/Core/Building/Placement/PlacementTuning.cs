// Placement limits: per-category slope caps (PLAN §5.3 check #3).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Slope ceilings per piece group. Foundation is identified by its catalogue id because it shares
    /// <see cref="BuildCategory.Structure"/> with walls and floors but is allowed a steeper site.
    /// </summary>
    public readonly struct PlacementTuning
    {
        public const float DefaultMaxSlopeWallFloorDegrees = 20f;
        public const float DefaultMaxSlopeFoundationDegrees = 25f;
        public const float DefaultMaxSlopeStationDegrees = 15f;
        public const float DefaultMaxSlopeTrapDegrees = 30f;

        /// <summary>The one Structure piece with its own slope band (PLAN §5.3).</summary>
        public const string FoundationPieceId = "foundation";

        public readonly float MaxSlopeWallFloorDegrees;
        public readonly float MaxSlopeFoundationDegrees;
        public readonly float MaxSlopeStationDegrees;
        public readonly float MaxSlopeTrapDegrees;

        public PlacementTuning(
            float maxSlopeWallFloorDegrees,
            float maxSlopeFoundationDegrees,
            float maxSlopeStationDegrees,
            float maxSlopeTrapDegrees)
        {
            RequireSlope(maxSlopeWallFloorDegrees, nameof(maxSlopeWallFloorDegrees));
            RequireSlope(maxSlopeFoundationDegrees, nameof(maxSlopeFoundationDegrees));
            RequireSlope(maxSlopeStationDegrees, nameof(maxSlopeStationDegrees));
            RequireSlope(maxSlopeTrapDegrees, nameof(maxSlopeTrapDegrees));

            MaxSlopeWallFloorDegrees = maxSlopeWallFloorDegrees;
            MaxSlopeFoundationDegrees = maxSlopeFoundationDegrees;
            MaxSlopeStationDegrees = maxSlopeStationDegrees;
            MaxSlopeTrapDegrees = maxSlopeTrapDegrees;
        }

        /// <summary>The PLAN values: wall/floor 20, foundation 25, stations 15, traps 30.</summary>
        public static PlacementTuning Default =>
            new PlacementTuning(
                DefaultMaxSlopeWallFloorDegrees,
                DefaultMaxSlopeFoundationDegrees,
                DefaultMaxSlopeStationDegrees,
                DefaultMaxSlopeTrapDegrees);

        /// <summary>Slope ceiling for a catalogue row.</summary>
        public float MaxSlopeDegreesFor(BuildPieceDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (string.Equals(def.Id, FoundationPieceId, StringComparison.Ordinal))
            {
                return MaxSlopeFoundationDegrees;
            }

            switch (def.Category)
            {
                case BuildCategory.Trap:
                    return MaxSlopeTrapDegrees;
                case BuildCategory.Station:
                    return MaxSlopeStationDegrees;
                default:
                    return MaxSlopeWallFloorDegrees;
            }
        }

        private static void RequireSlope(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 90f)
            {
                throw new ArgumentOutOfRangeException(name, "Slope limits must be finite and within [0, 90] degrees.");
            }
        }
    }
}
