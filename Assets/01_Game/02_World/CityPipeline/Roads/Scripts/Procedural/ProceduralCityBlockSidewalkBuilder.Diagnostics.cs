using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Ring-geometry measurement for <see cref="ProceduralCityBlockSidewalkBuilder"/>.
    /// </summary>
    /// <remarks>
    ///     These run on the band's two RINGS, before the mesher sees them. That ordering is the point:
    ///     it is what separates "the offset is wrong" from "the mesher cannot take this input", which a
    ///     first attempt at a road-aligned band could not tell apart and lost real time to.
    /// </remarks>
    public static partial class ProceduralCityBlockSidewalkBuilder
    {
        // ---- Diagnostics -------------------------------------------------------------------------------
        // These exist so the two failures that cost this builder the most time can be told apart FROM THE
        // LOG, without a render:
        //   * "the rings are not concentric"  -> WorstCornerConcentricityError (should sit at ~0)
        //   * "the band pinches or folds at the bend" -> MinBandWidthMeters against BandWidthMeters
        // and a third, "nothing road-aligned ran at all", from RoundedBlocks / RoadAlignedRings.

        /// <summary>Blocks whose outline has rounded corners and so needed a road-aligned band.</summary>
        public static int LastRoundedBlocks;

        /// <summary>Rounded blocks whose two rings both came back from the road-aligned builder.</summary>
        public static int LastRoadAlignedRings;

        /// <summary>Band meshes that emitted.</summary>
        public static int LastBlocksPlaced;

        /// <summary>
        ///     Worst difference, across every corner of every block, between the INNER ring's distance from
        ///     the shared arc centre and the same distance less the band width. Both band edges run along the
        ///     road only when this is ~0: it is the single number that says whether the edges are parallel.
        /// </summary>
        public static float LastWorstCornerConcentricityErrorMeters;

        /// <summary>Narrowest band seen, from the inner ring to the outer polyline.</summary>
        public static float LastMinBandWidthMeters = float.MaxValue;

        /// <summary>Widest band seen. A correct build has this equal to the narrowest.</summary>
        public static float LastMaxBandWidthMeters;

        /// <summary>Nominal band width the two extremes above should match.</summary>
        public static float LastNominalBandWidthMeters;

        /// <summary>Which block owns the worst numbers above, so a report can name it.</summary>
        public static int LastWorstBlockId;

        /// <summary>
        ///     The exact block list the band was last built from. Published so a diagnostic can read back
        ///     what the band was built from rather than re-deriving it, which is the only way to tell "this
        ///     corner's outline is wrong" apart from "the band is built wrong".
        /// </summary>
        public static IReadOnlyList<CityNamedArea> LastBlocksBuilt;

        /// <summary>The road polylines the band was last built against.</summary>
        public static IReadOnlyList<RoadPolyline> LastRoadsBuilt;

        /// <summary>
        ///     Driveway crossings offered to the band on the last build. 0 means the lot terrain step
        ///     painted no driveways, which is a different fault from one where they were painted and
        ///     the ramp still did not appear.
        /// </summary>
        public static int LastCrossingsOffered;

        /// <summary>
        ///     Crossing/block pairs that survived the per-block pre-filter, i.e. that were within reach
        ///     of a block's band. Zero here with a non-zero <see cref="LastCrossingsOffered"/> means the
        ///     crossing rects landed somewhere the bands are not.
        /// </summary>
        public static int LastCrossingsInRange;

        /// <summary>Id of the rounded block whose rings were sampled, or 0 when none was.</summary>
        public static int SampledBlockId;

        /// <summary>Corner mask of the sampled block.</summary>
        public static string SampledCorners;

        /// <summary>Bounds of the sampled block.</summary>
        public static Rect SampledBounds;

        /// <summary>Fillet radius the sampled block's outline should carry.</summary>
        public static float SampledFilletRadius;

        /// <summary>Arc centre the sampled block's corner should be built about.</summary>
        public static Vector2 SampledArcCentre;

        /// <summary>Radius range of the sampled block's own stored outline.</summary>
        public static float SampledOutlineMinRadius;

        /// <summary>Radius range of the sampled block's own stored outline.</summary>
        public static float SampledOutlineMaxRadius;

        /// <summary>Radius range of the band's inner ring.</summary>
        public static float SampledInnerMinRadius;

        /// <summary>Radius range of the band's inner ring.</summary>
        public static float SampledInnerMaxRadius;

        /// <summary>Radius range of the band's outer ring.</summary>
        public static float SampledOuterMinRadius;

        /// <summary>Radius range of the band's outer ring.</summary>
        public static float SampledOuterMaxRadius;

        public static void ResetDiagnostics()
        {
            LastRoundedBlocks = 0;
            LastRoadAlignedRings = 0;
            LastBlocksPlaced = 0;
            LastWorstCornerConcentricityErrorMeters = 0f;
            LastMinBandWidthMeters = float.MaxValue;
            LastMaxBandWidthMeters = 0f;
            LastNominalBandWidthMeters = 0f;
            LastWorstBlockId = 0;
            LastBlocksBuilt = null;
            LastRoadsBuilt = null;
            LastCrossingsOffered = 0;
            LastCrossingsInRange = 0;
            SampledBlockId = 0;
            SampledCorners = null;
            SampledArcCentre = Vector2.zero;
            SampledFilletRadius = 0f;
            SampledOutlineMinRadius = 0f;
            SampledOutlineMaxRadius = 0f;
            SampledInnerMinRadius = 0f;
            SampledInnerMaxRadius = 0f;
            SampledOuterMinRadius = 0f;
            SampledOuterMaxRadius = 0f;
        }

        /// <summary>
        ///     Records, for one block, whether the two rings are concentric and whether the band keeps its
        ///     width through the bend. Runs on the RINGS, before the mesher, which is the ordering that was
        ///     missing when a road-aligned builder was first attempted and the failure could not be attributed.
        /// </summary>
        private static void MeasureBand(
            CityNamedArea block,
            float districtInset,
            float bandWidth,
            List<Vector2> outerRing,
            List<Vector2> innerRing)
        {
            LastNominalBandWidthMeters = bandWidth;

            var rounded = block.HasRoundedOutline;
            if (rounded)
                LastRoundedBlocks++;

            if (rounded && outerRing.Count >= 3)
                LastRoadAlignedRings++;

            var minWidth = (float)Math.Round(MeasureExtremeBandWidth(innerRing, outerRing, findMin: true), 3);
            var maxWidth = (float)Math.Round(MeasureExtremeBandWidth(innerRing, outerRing, findMin: false), 3);
            if (minWidth < LastMinBandWidthMeters)
                LastMinBandWidthMeters = minWidth;
            if (maxWidth > LastMaxBandWidthMeters)
                LastMaxBandWidthMeters = maxWidth;

            // CONCENTRICITY, measured without needing to know where the arc centre is.
            //
            // Two earlier versions of this check did try to locate the centre and both produced FALSE
            // ALARMS - a 12.8 m and then a 20.6 m "error" on a build whose rings were exactly right, because
            // the rounded corner is only the bounds corner for some corner masks. A diagnostic that cries
            // wolf is worse than none.
            //
            // It does not need the centre. The claim being tested is "the outer ring is the inner ring
            // offset by the band width", and that is exactly the statement that the distance from every
            // inner-ring point to the outer polyline equals the band width. So the spread of that distance
            // IS the concentricity error, and it is measured directly on the rings.
            var spread = Mathf.Max(
                Mathf.Abs(maxWidth - bandWidth),
                Mathf.Abs(bandWidth - minWidth));
            if (spread > LastWorstCornerConcentricityErrorMeters)
            {
                LastWorstCornerConcentricityErrorMeters = spread;
                LastWorstBlockId = block.id;
            }

            CaptureRingSample(block, districtInset, bandWidth, outerRing, innerRing);
        }

        /// <summary>
        ///     Keeps the first rounded block's rings so a probe can report the radii they actually carry.
        /// </summary>
        /// <remarks>
        ///     The colour of this measurement is that it separates the two halves of the pipeline that a
        ///     rendered radius alone cannot: whether the BLOCK OUTLINE already sits wrong, or whether the
        ///     OFFSET from that outline went the wrong way. A block whose outline reads the fillet radius and
        ///     whose outer ring reads that plus the band width is being built correctly regardless of how the
        ///     finished mesh looks.
        /// </remarks>
        private static void CaptureRingSample(
            CityNamedArea block,
            float districtInset,
            float bandWidth,
            List<Vector2> outerRing,
            List<Vector2> innerRing)
        {
            if (!block.HasRoundedOutline || SampledBlockId != 0)
                return;

            SampledBlockId = block.id;
            SampledCorners = block.roundedCorners.ToString();
            SampledBounds = block.boundsXZ;

            // The block's own corner arc: fillet radius is arterialCornerRadius - districtInset, and it is
            // centred that far in from whichever rect corner the outline was trimmed at.
            var fillet = Mathf.Max(0.25f, block.arterialCornerRadiusMeters - districtInset);
            SampledFilletRadius = fillet;

            var corner = ResolveTrimmedCorner(block.outlineXZ, block.boundsXZ);
            SampledArcCentre = corner + new Vector2(
                corner.x < block.boundsXZ.center.x ? fillet : -fillet,
                corner.y < block.boundsXZ.center.y ? fillet : -fillet);

            SampledOutlineMinRadius = MinRadius(block.outlineXZ, SampledArcCentre);
            SampledOutlineMaxRadius = MaxRadius(block.outlineXZ, SampledArcCentre);
            SampledInnerMinRadius = MinRadius(innerRing, SampledArcCentre);
            SampledInnerMaxRadius = MaxRadius(innerRing, SampledArcCentre);
            SampledOuterMinRadius = MinRadius(outerRing, SampledArcCentre);
            SampledOuterMaxRadius = MaxRadius(outerRing, SampledArcCentre);
        }

        private static Vector2 ResolveTrimmedCorner(Vector2[] outline, Rect rect)
        {
            var corners = new[]
            {
                new Vector2(rect.xMin, rect.yMin),
                new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMax, rect.yMax),
                new Vector2(rect.xMin, rect.yMax)
            };

            var best = corners[0];
            var worst = -1f;
            for (var c = 0; c < corners.Length; c++)
            {
                var nearest = float.MaxValue;
                if (outline != null)
                {
                    for (var p = 0; p < outline.Length; p++)
                        nearest = Mathf.Min(nearest, Vector2.Distance(outline[p], corners[c]));
                }

                if (nearest <= worst)
                    continue;

                worst = nearest;
                best = corners[c];
            }

            return best;
        }

        private static float MinRadius(IReadOnlyList<Vector2> points, Vector2 centre)
        {
            var best = float.MaxValue;
            if (points == null)
                return 0f;
            for (var i = 0; i < points.Count; i++)
                best = Mathf.Min(best, Vector2.Distance(points[i], centre));
            return best < float.MaxValue ? best : 0f;
        }

        private static float MaxRadius(IReadOnlyList<Vector2> points, Vector2 centre)
        {
            var best = 0f;
            if (points == null)
                return 0f;
            for (var i = 0; i < points.Count; i++)
                best = Mathf.Max(best, Vector2.Distance(points[i], centre));
            return best;
        }

        /// <summary>
        ///     Widest or narrowest gap from the inner ring to the outer polyline, sampled densely enough that
        ///     a pinch between ring vertices cannot hide.
        /// </summary>
        /// <remarks>
        ///     Both extremes matter and for different reasons: a band that FOLDS reports a near-zero width,
        ///     and a band that BULGES reports one larger than nominal. On a correct build both ends sit at
        ///     the band width, because the outer ring is the inner ring offset by exactly that much.
        /// </remarks>
        private static float MeasureExtremeBandWidth(
            IReadOnlyList<Vector2> innerRing,
            IReadOnlyList<Vector2> outerRing,
            bool findMin)
        {
            if (innerRing == null || outerRing == null || innerRing.Count < 2 || outerRing.Count < 2)
                return 0f;

            var extreme = findMin ? float.MaxValue : float.MinValue;
            for (var i = 0; i < innerRing.Count; i++)
            {
                var a = innerRing[i];
                var b = innerRing[(i + 1) % innerRing.Count];
                var samples = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(a, b) / 0.5f), 1, 16);
                for (var s = 0; s < samples; s++)
                {
                    var point = Vector2.Lerp(a, b, s / (float)samples);
                    var distance = DistanceToPolyline(point, outerRing);
                    if (findMin ? distance < extreme : distance > extreme)
                        extreme = distance;
                }
            }

            if (findMin)
                return extreme < float.MaxValue ? extreme : 0f;
            return extreme > float.MinValue ? extreme : 0f;
        }

        private static float DistanceToPolyline(Vector2 point, IReadOnlyList<Vector2> polyline)
        {
            var best = float.MaxValue;
            for (var i = 0; i < polyline.Count; i++)
            {
                var a = polyline[i];
                var b = polyline[(i + 1) % polyline.Count];
                var delta = b - a;
                var lengthSq = delta.sqrMagnitude;
                var t = lengthSq > 0.000001f ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / lengthSq) : 0f;
                var distance = Vector2.Distance(point, a + delta * t);
                if (distance < best)
                    best = distance;
            }

            return best;
        }

    }
}
