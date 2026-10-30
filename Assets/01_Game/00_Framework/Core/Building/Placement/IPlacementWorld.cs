// Port the pure placement validator reads; the Unity host implements it (PLAN §5.3/§10.2).
namespace Zombera.Building
{
    /// <summary>
    /// Everything <see cref="PlacementValidator"/> needs to know about the live world. Keeping this an
    /// interface is what lets the core stay Unity-free and the validator be tested offline.
    /// </summary>
    public interface IPlacementWorld
    {
        /// <summary>#1 True when the game state is LoadingWorld, Playing or Paused.</summary>
        bool GameStatePlaying { get; }

        /// <summary>#2 True when a resolved tile at <paramref name="position"/> is at least ContentReady.</summary>
        bool TileReady(Vec3 position);

        /// <summary>#3 Terrain slope in degrees at a horizontal world point.</summary>
        float SlopeDegreesAt(float x, float z);

        /// <summary>#5 Largest height error (metres) under the footprint, used by the pad rule.</summary>
        float FootprintHeightError(Footprint2D footprint);

        /// <summary>
        /// #4 True when the footprint overlaps a blocking unit/prop/house. <paramref name="excludeAnchorId"/>
        /// is the fortify anchor to skip, or 0 when there is none.
        /// </summary>
        bool OverlapsBlocking(Footprint2D footprint, int excludeAnchorId);

        /// <summary>#6 True when at least one builder can reach the piece centre.</summary>
        bool ReachableByBuilder(Vec3 position);

        /// <summary>#7 True when the footprint would block the only ground-floor entrance of an occupied house.</summary>
        bool BlocksOnlyOccupiedEntrance(Footprint2D footprint);

        /// <summary>#8 True when the house footprint at the point belongs to another player.</summary>
        bool OwnedByOther(Vec3 position, out int houseId);

        /// <summary>#10 True when the point is inside the resolved world tile's bounds.</summary>
        bool InsideResolvedTile(Vec3 position);
    }
}
