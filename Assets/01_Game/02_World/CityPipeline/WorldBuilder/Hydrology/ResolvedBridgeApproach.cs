using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Physical road-facing sockets resolved after bridge kit placement.</summary>
    public readonly struct ResolvedBridgeApproach
    {
        public readonly ulong StableId;
        public readonly int RoadId;
        public readonly RoadClass RoadClass;
        public readonly Vector3 EntryApproachWorld;
        public readonly Vector3 ExitApproachWorld;

        /// <summary>
        ///     Grade-limited ramp the road needs to climb from its own level to the entry approach socket.
        ///     Consumed by the asphalt approach blend and the terrain stamp.
        /// </summary>
        public readonly float EntryRampMeters;

        /// <summary>Grade-limited ramp length at the exit approach socket.</summary>
        public readonly float ExitRampMeters;

        /// <summary>
        ///     The stored ramp profile for each end, carried from the crossing artifact. The asphalt sampler reads
        ///     this instead of re-blending the terrain it just had raised, so a stage-28 replay cannot compound.
        /// </summary>
        public readonly BridgeRampProfile EntryRampProfile;

        /// <inheritdoc cref="EntryRampProfile" />
        public readonly BridgeRampProfile ExitRampProfile;

        public ResolvedBridgeApproach(
            ulong stableId,
            int roadId,
            RoadClass roadClass,
            Vector3 entryApproachWorld,
            Vector3 exitApproachWorld,
            float entryRampMeters = 0f,
            float exitRampMeters = 0f,
            BridgeRampProfile entryRampProfile = null,
            BridgeRampProfile exitRampProfile = null)
        {
            StableId = stableId;
            RoadId = roadId;
            RoadClass = roadClass;
            EntryApproachWorld = entryApproachWorld;
            ExitApproachWorld = exitApproachWorld;
            EntryRampMeters = entryRampMeters;
            ExitRampMeters = exitRampMeters;
            EntryRampProfile = entryRampProfile;
            ExitRampProfile = exitRampProfile;
        }

        public Vector2 EntryXZ => new(EntryApproachWorld.x, EntryApproachWorld.z);
        public Vector2 ExitXZ => new(ExitApproachWorld.x, ExitApproachWorld.z);
    }
}
