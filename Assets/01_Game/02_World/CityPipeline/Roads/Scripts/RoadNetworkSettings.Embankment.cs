// RoadNetworkSettings.Embankment.cs — the bridge-approach embankment settings.
//
// Scope: the three serialized values the stage-27 cell-wise embankment pass reads (side slope, toe
// smooth-out, cap-measurement step) and the three safe accessors that keep an older serialized
// RoadNetworkSettings asset usable when a field deserializes as 0. Split out of RoadNetworkSettings.cs
// by brief 95 so the primary file stays under AGENTS.md section 2's 500-line limit. Field names, types
// and defaults are unchanged, so existing RoadNetworkSettings assets deserialize exactly as before.
using UnityEngine;

namespace Zombera.World.Roads
{
    public sealed partial class RoadNetworkSettings
    {
        [Tooltip(
            "Horizontal run of a bridge-approach embankment's side slope per 1 m of rise. 2 is the usual road " +
            "embankment, 1:2 = 26.6 degrees; a 20 m cut/fill then needs 40 m of lateral room a side. This is the " +
            "serialized rule the stage-27 cell-wise pass reads; lowering it steepens every ramp in the world.")]
        [Min(0.25f)] public float bridgeRampSideSlope = 2f;

        [Tooltip(
            "Distance over which an embankment side slope is smoothed into natural ground at its toe, so the " +
            "join is not a crease. 0 disables the smooth-out and leaves the geometric kink.")]
        [Min(0f)] public float bridgeRampToeBlendMeters = 2f;

        [Tooltip(
            "Lateral step the embankment guard walks when it measures room before another road, a city pad, a " +
            "tunnel portal/bore or water. Smaller finds a narrower claim; it is a build-time cost only.")]
        [Min(1f)] public float bridgeRampCapStepMeters = 2f;

        /// <summary>
        ///     Authored side slope, with the 1:2 default used when an older serialized asset carries 0. A world
        ///     asset saved before this field existed deserializes 0, which is not a slope; treating it as 1:2 keeps
        ///     those worlds shippable instead of turning every embankment into a vertical wall.
        /// </summary>
        public float RampSideSlope =>
            bridgeRampSideSlope > 0.01f ? bridgeRampSideSlope : BridgeRampEmbankment.DefaultSlopeRunPerMetre;

        /// <summary>Authored toe smooth-out, with the 2 m default for older serialized assets.</summary>
        public float RampToeBlendMeters =>
            bridgeRampToeBlendMeters > 0.01f ? bridgeRampToeBlendMeters : BridgeRampEmbankment.DefaultToeBlendMeters;

        /// <summary>Authored cap-measurement step, with the 2 m default for older serialized assets.</summary>
        public float RampCapStepMeters => bridgeRampCapStepMeters >= 1f ? bridgeRampCapStepMeters : 2f;
    }
}
