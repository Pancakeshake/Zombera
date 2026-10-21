using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The band's resolved build parameters and the per-block filtering of driveway crossings.
    /// </summary>
    /// <remarks>
    ///     Split out of <c>ProceduralCityBlockSidewalkBuilder</c> when the crossing feature took that
    ///     file past 450 lines. Both of these exist for the same reason: this builder runs once per
    ///     block over the largest mesh in the world, so the settings are resolved once and the
    ///     crossings are narrowed to the block before the mesher ever sees them.
    /// </remarks>
    public static partial class ProceduralCityBlockSidewalkBuilder
    {
        /// <summary>
        ///     Everything the band mesher needs that comes from <see cref="RoadNetworkSettings"/>, resolved
        ///     once per build. Bundled rather than passed as ten positional arguments through two methods.
        /// </summary>
        private readonly struct BandBuildParams
        {
            public readonly float DistrictInset;
            public readonly float BandWidth;
            public readonly float RoadHalf;
            public readonly float Lift;
            public readonly float BevelWidth;
            public readonly float OuterEdgeDrop;
            public readonly float UvTile;
            public readonly float BaseDepth;
            public readonly float SampleLiftMeters;
            public readonly float CrossingTopOffset;
            public readonly float CrossingLengthMultiplier;

            /// <summary>
            ///     Whether driveway crossings are allowed to dish the band. Carried here rather than read
            ///     from the settings at the call site so the settings only have to reach this file once.
            /// </summary>
            public readonly bool CrossingsEnabled;

            private BandBuildParams(float districtInset, float bandWidth, float roadHalf, float lift,
                float bevelWidth, float outerEdgeDrop, float uvTile, float baseDepth, float sampleLift,
                float crossingTopOffset, float crossingLengthMultiplier, bool crossingsEnabled)
            {
                DistrictInset = districtInset;
                BandWidth = bandWidth;
                RoadHalf = roadHalf;
                Lift = lift;
                BevelWidth = bevelWidth;
                OuterEdgeDrop = outerEdgeDrop;
                UvTile = uvTile;
                BaseDepth = baseDepth;
                SampleLiftMeters = sampleLift;
                CrossingTopOffset = crossingTopOffset;
                CrossingLengthMultiplier = crossingLengthMultiplier;
                CrossingsEnabled = crossingsEnabled;
            }

            /// <param name="sampleLiftMeters">
            ///     The lift the caller's height sampler already carries, so the mesher can recover the raw
            ///     ground under a station. It is what lets a cut end and a driveway dip taper to the
            ///     TERRAIN rather than to some arbitrary height above it.
            /// </param>
            public static BandBuildParams FromSettings(RoadNetworkSettings settings, float sampleLiftMeters)
            {
                var districtInset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
                // Same owner as the value the block grid insets its cells by, so "the band starts at the
                // road edge" is true by construction rather than by two copies of the arithmetic agreeing.
                var roadHalf = settings.ResolveCarriagewayHalfWidthMeters();
                var extraWidth = Mathf.Max(0f, settings.proceduralSidewalkExtraWidthMeters);

                return new BandBuildParams(
                    districtInset,
                    // The outline offset that produces the outer ring, so growing this moves the ROAD-facing
                    // edge into the carriageway and leaves the lot-facing edge - which is the block outline
                    // the lots, driveways and fences are all placed from - exactly where it was.
                    Mathf.Max(MinBandSpanMeters, districtInset - roadHalf + extraWidth),
                    roadHalf,
                    Mathf.Max(0f, settings.proceduralSidewalkLiftMeters),
                    Mathf.Max(0.05f, settings.proceduralSidewalkBevelWidthMeters),
                    Mathf.Max(0f, settings.proceduralSidewalkOuterEdgeDropMeters),
                    Mathf.Max(0.25f, settings.footpathUvWorldUnitsPerTile),
                    // The base's depth below the sampled height. Negative buries it. See the settings
                    // tooltip: the sampled height is the ground-clamped one, so this and
                    // roadGroundClearanceMeters together decide how far the slab's edge sits above terrain.
                    settings.proceduralSidewalkBaseDepthMeters,
                    sampleLiftMeters,
                    settings.proceduralSidewalkDrivewayTopOffsetMeters,
                    Mathf.Max(1f, settings.proceduralSidewalkDrivewayLengthMultiplier),
                    settings.proceduralSidewalkDrivewayCrossingsEnabled);
            }
        }

        /// <summary>
        ///     Scratch for <see cref="FilterCrossingsToBlock"/>. Reused across blocks because it is read
        ///     and discarded within one call - nothing retains it past the block it was filled for.
        /// </summary>
        private static readonly List<SidewalkDrivewayCrossing> BlockCrossingScratch = new(8);

        /// <summary>
        ///     The crossings within reach of one block's band.
        /// </summary>
        /// <remarks>
        ///     The block rect is grown by the crossing's own outward reach, so a crossing that straddles
        ///     the block edge is not rejected before the band sees it. Without this filter the mesher
        ///     would test every crossing in the city against every station.
        /// </remarks>
        private static List<SidewalkDrivewayCrossing> FilterCrossingsToBlock(
            IReadOnlyList<SidewalkDrivewayCrossing> crossings, Rect blockBounds)
        {
            if (crossings == null || crossings.Count == 0)
                return null;

            var reach = SidewalkDrivewayCrossing.OutwardReachMeters + 2f;
            var footprint = Rect.MinMaxRect(
                blockBounds.xMin - reach, blockBounds.yMin - reach,
                blockBounds.xMax + reach, blockBounds.yMax + reach);

            BlockCrossingScratch.Clear();
            for (var i = 0; i < crossings.Count; i++)
            {
                if (footprint.Overlaps(crossings[i].BoundsXZ))
                    BlockCrossingScratch.Add(crossings[i]);
            }

            if (BlockCrossingScratch.Count == 0)
                return null;

            LastCrossingsInRange += BlockCrossingScratch.Count;
            return BlockCrossingScratch;
        }
    }
}
