// Payload of PlayerPlacementHost.PlacementConfirmed: the confirmed pose other listeners observe.
using Zombera.Building;

namespace Zombera.World.Placement
{
    /// <summary>
    /// One player-confirmed placement, raised before the host commits it. B3's commit path
    /// (PlayerPlacementHost.Commit.cs) creates the site and posts the build job; this event stays the
    /// read-only notification for HUD/telemetry listeners.
    /// </summary>
    public readonly struct PlacementConfirmed
    {
        /// <summary>Catalogue id of the piece (<see cref="BuildPieceDef.Id"/>), e.g. <c>wall</c>.</summary>
        public readonly string DefId;

        /// <summary>Absolute tier 1..4 that was validated (its cost is what <see cref="IMaterialQuery"/> saw).</summary>
        public readonly int Tier;

        /// <summary>Validated yaw-only pose, already socket-mated or grid-snapped.</summary>
        public readonly PiecePose Pose;

        public PlacementConfirmed(string defId, int tier, PiecePose pose)
        {
            DefId = defId;
            Tier = tier;
            Pose = pose;
        }

        public override string ToString() => DefId + " T" + Tier + " " + Pose;
    }
}
