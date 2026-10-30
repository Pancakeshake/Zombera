// Inputs to one pure placement validation (PLAN §5.1).
using System;

namespace Zombera.Building
{
    /// <summary>Candidate pose plus the row/tier it belongs to and the fortify anchor to ignore.</summary>
    public readonly struct PlacementRequest
    {
        public readonly BuildPieceDef Def;
        public readonly int Tier;
        public readonly PiecePose Pose;

        /// <summary>Fortify anchor to skip in the overlap test; 0 when there is none.</summary>
        public readonly int ExcludeAnchorId;

        public PlacementRequest(BuildPieceDef def, int tier, PiecePose pose, int excludeAnchorId)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            Tier = tier;
            Pose = pose;
            ExcludeAnchorId = excludeAnchorId;
        }

        public PlacementRequest(BuildPieceDef def, int tier, PiecePose pose)
            : this(def, tier, pose, 0)
        {
        }
    }
}
