// A snapped pose plus the rule that produced it.
namespace Zombera.Building
{
    /// <summary>
    /// The result of <see cref="PlacementSnapper"/>: the final pose and whether it came from a socket
    /// mate or the grid fallback. Never both — see <see cref="PlacementSnapper.Resolve"/>.
    /// </summary>
    public readonly struct PlacementSnap
    {
        public readonly PiecePose Pose;
        public readonly SnapSource Source;

        public PlacementSnap(PiecePose pose, SnapSource source)
        {
            Pose = pose;
            Source = source;
        }

        public bool UsedSocket => Source == SnapSource.Socket;

        public override string ToString() => Source + " " + Pose;
    }
}
