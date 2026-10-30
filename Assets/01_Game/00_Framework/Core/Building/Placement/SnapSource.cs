// How a candidate pose was produced: a socket mate, or the grid/free fallback (PLAN §5.1).
namespace Zombera.Building
{
    public enum SnapSource
    {
        /// <summary>No snapping was applied (callers that already have a final pose).</summary>
        None = 0,

        /// <summary>Pose came from <see cref="PlacementGrid"/> (cell lattice + yaw step).</summary>
        Grid = 1,

        /// <summary>Pose came from a <see cref="SocketModel"/> mate.</summary>
        Socket = 2
    }
}
