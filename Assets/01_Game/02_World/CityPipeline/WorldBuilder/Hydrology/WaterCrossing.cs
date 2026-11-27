using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Resolved road water crossing between abutments.</summary>
    public readonly struct WaterCrossing
    {
        public readonly ulong StableId;
        public readonly int RoadId;
        public readonly Vector2 EntryXZ;
        public readonly Vector2 ExitXZ;
        public readonly float WidthMeters;
        public readonly float MaximumDepthMeters;

        /// <summary>Deck top at the entry end, at the road's own level.</summary>
        public readonly float EntryDeckWorldY;

        /// <summary>Deck top at the exit end, at the road's own level.</summary>
        public readonly float ExitDeckWorldY;

        public readonly RoadClass RoadClass;
        public readonly WaterCrossingPolicy Policy;

        /// <summary>
        ///     Length of the grade-limited ramp the road needs to climb to the entry deck end, in metres. The
        ///     terrain stamp and the asphalt approach both blend over this distance instead of a fixed 12 m.
        /// </summary>
        public readonly float EntryRampMeters;

        /// <summary>Length of the grade-limited ramp at the exit end, in metres.</summary>
        public readonly float ExitRampMeters;

        /// <summary>
        ///     The entry ramp's once-computed station-to-height table, built from PRE-STAMP ground at stage 26 and
        ///     carried here so the stage-27 stamper and the stage-28 asphalt sampler read the same numbers.
        /// </summary>
        public readonly BridgeRampProfile EntryRampProfile;

        /// <summary>Same, for the exit end.</summary>
        public readonly BridgeRampProfile ExitRampProfile;

        /// <summary>Water body the span crosses; River and Lake always get a bridge.</summary>
        public readonly WorldWaterClass WaterClass;

        /// <summary>Highest water surface the deck solver cleared along the span, or 0 when none resolved.</summary>
        public readonly float WaterSurfaceWorldY;

        /// <summary>River/lake freeboard the deck must clear above the water surface.</summary>
        public readonly float FreeboardMeters;

        /// <summary>Worst gap between the deck underside and the water surface along the span.</summary>
        public readonly float MinimumDeckClearanceMeters;

        /// <summary>
        ///     Source-compatible single-height overload. Some offline harnesses still construct a crossing from the
        ///     old <c>deckWorldY</c> field; a LEVEL deck is exactly what that one height meant, so both ends take it.
        /// </summary>
        public WaterCrossing(
            ulong stableId,
            int roadId,
            Vector2 entryXZ,
            Vector2 exitXZ,
            float widthMeters,
            float maximumDepthMeters,
            float deckWorldY,
            RoadClass roadClass,
            WaterCrossingPolicy policy = WaterCrossingPolicy.Bridge)
            : this(
                stableId, roadId, entryXZ, exitXZ, widthMeters, maximumDepthMeters,
                deckWorldY, deckWorldY, roadClass, policy)
        {
        }

        public WaterCrossing(
            ulong stableId,
            int roadId,
            Vector2 entryXZ,
            Vector2 exitXZ,
            float widthMeters,
            float maximumDepthMeters,
            float entryDeckWorldY,
            float exitDeckWorldY,
            RoadClass roadClass,
            WaterCrossingPolicy policy,
            float entryRampMeters = 0f,
            float exitRampMeters = 0f,
            BridgeRampProfile entryRampProfile = null,
            BridgeRampProfile exitRampProfile = null,
            WorldWaterClass waterClass = WorldWaterClass.None,
            float waterSurfaceWorldY = 0f,
            float freeboardMeters = 0f,
            float minimumDeckClearanceMeters = 0f)
        {
            EntryRampMeters = entryRampMeters;
            ExitRampMeters = exitRampMeters;
            EntryRampProfile = entryRampProfile;
            ExitRampProfile = exitRampProfile;
            WaterClass = waterClass;
            WaterSurfaceWorldY = waterSurfaceWorldY;
            FreeboardMeters = freeboardMeters;
            MinimumDeckClearanceMeters = minimumDeckClearanceMeters;
            StableId = stableId;
            RoadId = roadId;
            EntryXZ = entryXZ;
            ExitXZ = exitXZ;
            WidthMeters = widthMeters;
            MaximumDepthMeters = maximumDepthMeters;
            EntryDeckWorldY = entryDeckWorldY;
            ExitDeckWorldY = exitDeckWorldY;
            RoadClass = roadClass;
            Policy = policy;
        }

        /// <summary>
        ///     Mid-span deck height. The deck is normally sloped, so this is the value the midpoint-only consumers
        ///     (causeway placement, probes) can use; the bridge placer reads the two ends.
        /// </summary>
        public float DeckWorldY => (EntryDeckWorldY + ExitDeckWorldY) * 0.5f;

        public Vector2 PositionXZ => (EntryXZ + ExitXZ) * 0.5f;
    }
}
