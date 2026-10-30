// Payload of PlayerPlacementHost.PlacementConfirmed: what B2b needs to create the site and post the job.
using Zombera.Building;

namespace Zombera.World.Placement
{
    /// <summary>
    /// One player-confirmed placement. The host raises this and does nothing else with it - no final
    /// piece is instantiated and no build job is posted here (PLAN §5.4 commit is B2b's).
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
