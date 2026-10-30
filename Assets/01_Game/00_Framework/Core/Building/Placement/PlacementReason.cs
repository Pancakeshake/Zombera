// Closed set of placement outcomes (PLAN §5.3). Exactly one is reported per validation.
namespace Zombera.Building
{
    public enum PlacementReason
    {
        /// <summary>Placement is valid.</summary>
        None = 0,

        /// <summary>#1 The game is not in LoadingWorld/Playing/Paused.</summary>
        NotPlaying = 1,

        /// <summary>#2 No resolved world tile is at least ContentReady.</summary>
        TileNotReady = 2,

        /// <summary>#3 Terrain slope exceeds the piece category's limit.</summary>
        Slope = 3,

        /// <summary>#4 The footprint overlaps a blocking unit, prop or house.</summary>
        Overlap = 4,

        /// <summary>#5 Footprint height error is above 1.0 m; a flatten pad job is required first.</summary>
        NeedsPad = 5,

        /// <summary>#6 No builder can reach the piece centre.</summary>
        Unreachable = 6,

        /// <summary>#7 The piece would block the only ground-floor entrance of an occupied house.</summary>
        BlocksEntrance = 7,

        /// <summary>#8 The house footprint belongs to another player; a WARNING, never a failure.</summary>
        Vandalism = 8,

        /// <summary>#9 The builder bag + nearby storage cannot pay the tier cost.</summary>
        NoMaterials = 9,

        /// <summary>#10 The pose falls outside the resolved tile bounds.</summary>
        OutOfTile = 10
    }
}
