using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Beveled sidewalk/curb band meshes between two polylines (inner road edge, outer lot edge).
    /// </summary>
    public static partial class RoadMeshBuilder
    {
        /// <summary>
        ///     Which ends of a band are real CUTS, and so should ramp down into the ground.
        /// </summary>
        /// <remarks>
        ///     Passed in, never inferred. The mesher cannot tell a cut end from an ordinary one - both are
        ///     simply where the polyline stops - and an earlier version tried to, by treating any polyline
        ///     that did not close on itself as cut at BOTH ends. A perimeter run is exactly that shape: a
        ///     plain open arc of the block outline, so the whole outer pavement ramped at both ends of
        ///     every run whether or not anything had cut it.
        /// </remarks>
        [Flags]
        internal enum BandRampEnds
        {
            None = 0,
            Start = 1,
            End = 2,
            Both = Start | End,
        }

        // The kerb section dimensions and the driveway-crossing dip live in
        // RoadMeshBuilder.KerbSection.cs. They are the numbers this sweep asks for, not part of it.

        /// <summary>
        ///     Builds the band's vertices, UVs and triangle indices. Pure: no Mesh and no engine object,
        ///     so the profile and its triangulation can be measured offline by a patch check.
        /// </summary>
        internal static bool TryBuildBeveledBandGeometry(
            List<Vector2> outerPolyline,
            List<Vector2> innerPolyline,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile,
            float bevelWidthMeters,
            float topLiftMeters,
            float outerEdgeDropMeters,
            float baseHeightMeters,
            float endBevelMeters,
            BandRampEnds rampEnds,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            float sampleLiftMeters,
            float crossingTopOffsetMeters,
            float crossingLengthMultiplier,
            out List<Vector3> outVerts,
            out List<Vector2> outUvs,
            out List<int> outTris)
        {
            outVerts = null;
            outUvs = null;
            outTris = null;

            if (!TryPrepareMatchedBandPolylines(outerPolyline, innerPolyline, out var outer, out var inner, out var avgWidth))
                return false;
            if (sampleHeight == null)
                return false;

            var bevel = Mathf.Clamp(bevelWidthMeters, 0.05f, avgWidth * 0.45f);

            // Both bases sit at the SAME height, slightly below ground, so the slab is embedded in
            // the terrain rather than resting on it. That closes the kerb slit without the two ends
            // having to agree by coincidence, and the buried depth is one tunable number.
            // Negative = below ground.
            var tile = Mathf.Max(0.25f, uvWorldUnitsPerTile);
            var stationCount = outer.Count;
            var verts = new List<Vector3>(stationCount * BeveledBandProfilePoints);
            var uvs = new List<Vector2>(stationCount * BeveledBandProfilePoints);
            var tris = new List<int>((stationCount - 1) * (BeveledBandProfilePoints - 1) * 6);
            var alongMeters = 0f;
            var innerAlongMeters = 0f;

            var ends = ResolveEndBevel(outer, endBevelMeters, rampEnds, out var totalLength, out var rampLength);

            for (var i = 0; i < stationCount; i++)
            {
                var innerPoint = inner[i];
                var outerPoint = outer[i];
                var delta = outerPoint - innerPoint;
                var bandWidth = Mathf.Max(delta.magnitude, 0.001f);
                var across = delta.sqrMagnitude > 0.000001f ? delta / bandWidth : Vector2.right;
                var stationBevel = Mathf.Min(bevel, bandWidth * 0.45f);
                var innerTopPoint = innerPoint + across * stationBevel;
                var outerTopPoint = outerPoint - across * stationBevel;
                // The road slab is lifted off the ground by roadSurfaceLiftMeters, so a base resting
                // at raw ground height leaves the road edge proud and opens a visible slit along the
                // kerb. Sinking the base below ground closes it; both ends use the same depth.
                var innerBaseY = sampleHeight(innerPoint) + baseHeightMeters;
                var innerTopY = sampleHeight(innerTopPoint) + topLiftMeters;
                var outerTopY = sampleHeight(outerTopPoint) + topLiftMeters;
                var outerBaseY = sampleHeight(outerPoint) + baseHeightMeters;

                // TERRAIN, in the only datum this method has. sampleHeight already carries a lift, so the
                // raw ground under the station is the sampled height less that lift - and the sampled
                // height is recoverable from the base, which is this same sample plus baseHeightMeters.
                // Derived rather than sampled again: it is free, and it cannot disagree with the base.
                var stationTerrainY = Mathf.Min(innerBaseY, outerBaseY) - baseHeightMeters - sampleLiftMeters;

                // END BEVEL. A CUT end - a highway exit, a crossing - would otherwise stop in a square
                // step with a bare vertical face at the cut. Ramp the top down TO THE TERRAIN over the
                // last rampLength metres at each end the caller flagged, so the pavement runs out into
                // the ground rather than stopping in the air above it. An end that is NOT a cut keeps
                // full lift and simply abuts whatever it meets, which is what stops a run boundary the
                // block layout happened to produce from reading as a cut in the pavement.
                if (ends != BandRampEnds.None && topLiftMeters > 0f)
                {
                    var full = 1f;
                    if ((ends & BandRampEnds.Start) != 0)
                        full = Mathf.Min(full, Mathf.Clamp01(alongMeters / rampLength));
                    if ((ends & BandRampEnds.End) != 0)
                        full = Mathf.Min(full, Mathf.Clamp01((totalLength - alongMeters) / rampLength));
                    innerTopY = Mathf.Lerp(stationTerrainY, innerTopY, full);
                    outerTopY = Mathf.Lerp(stationTerrainY, outerTopY, full);
                }

                // DRIVEWAY CROSSING - the dropped kerb and its apron.
                //
                // The drop is applied PER VERTEX according to how far that vertex sits in from the
                // road edge, not as one uniform squash of the profile. The uniform version sank the
                // lot side by the full 0.12 m along with the kerb, which is a saucer rather than a
                // vehicle crossing: it takes the pedestrian footway down to grade as well, and it is
                // why a crossed driveway read as a hole in the pavement with no apron in it.
                //
                // With the fall concentrated at the road edge, the kerb and the first ~0.3 m behind
                // it take the whole drop and the last 0.6 m before the lot stays at grade - so the
                // crossing reads as a kerb ramping into an apron, and the footway a pedestrian uses
                // is still a footway.
                var crossingFactor = 0f;
                if (crossings != null)
                {
                    crossingFactor = ResolveCrossingFactor(
                        (innerPoint + outerPoint) * 0.5f, crossings, crossingLengthMultiplier);
                }

                if (crossingFactor > 0f)
                {
                    // The point t=0 is on the road side and t=1 on the lot side - verified against the
                    // swept profile, where the road base sits at u=-0.15 with the LOWER y (the kerb
                    // face reaches down to the carriageway) and the lot base at u=1.10 with the
                    // higher one.
                    var crownBaseY = Mathf.Min(innerBaseY, outerBaseY);
                    var crownTopY = Mathf.Max(innerTopY, outerTopY);
                    var target = stationTerrainY + crossingTopOffsetMeters;
                    var flatScale = Mathf.Clamp(
                        (target - crownBaseY) / Mathf.Max(crownTopY - crownBaseY, 0.01f),
                        MinCrossingCrownScale, 1f);

                    var dipped = false;
                    // The two sides are transformed in the band's own order (lot side first, then
                    // road side), so no vertex spacing is assumed and the existing profile loops
                    // stay untouched.
                    var lotTopShift = 0f;
                    var lotBaseShift = 0f;
                    var roadTopShift = 0f;
                    var roadBaseShift = 0f;

                    for (var side = 0; side < 2; side++)
                    {
                        var lotSide = side == 0;
                        var topBefore = lotSide ? innerTopY : outerTopY;
                        var baseBefore = lotSide ? innerBaseY : outerBaseY;
                        // A touch past the road edge, so the road-side flat top is already dropping.
                        var fromRoad = lotSide ? bandWidth : 0.01f;

                        var blend = ResolveCrossingDipBlend(fromRoad);
                        if (blend >= 1f)
                            continue;

                        var scale = Mathf.Lerp(flatScale, 1f, blend);
                        // Applied as an OFFSET from the vertex's own height, not by scaling about a
                        // shared base. Both would reach the same crown, but scaling about the shared
                        // base also lowers the lot-side base by the same amount and drags the lot
                        // edge below grade - which is the defect this whole change removes.
                        var drop = (1f - scale) * (topBefore - crownBaseY) * crossingFactor;

                        if (lotSide)
                        {
                            lotTopShift = -drop;
                            lotBaseShift = -(1f - scale) * (baseBefore - crownBaseY)
                                * Mathf.Min(crossingFactor, 0.5f);
                        }
                        else
                        {
                            roadTopShift = -drop;
                            roadBaseShift = -(1f - scale) * (baseBefore - crownBaseY)
                                * Mathf.Min(crossingFactor, 0.5f);
                        }
                        dipped = true;
                    }

                    innerTopY += lotTopShift;
                    innerBaseY += lotBaseShift;
                    outerTopY += roadTopShift;
                    outerBaseY += roadBaseShift;

                    if (dipped)
                    {
                        LastCrossingStationsDipped++;
                        // Recorded rather than left local: "the lot side stayed at grade" is exactly
                        // the claim this change makes, and a number beats a picture for it. The lot
                        // top shift is the one that must go to zero.
                        LastCrossingLotTopDropMeters = lotTopShift;
                        LastCrossingRoadTopDropMeters = roadTopShift;
                    }
                }

                if (i > 0)
                {
                    alongMeters += Vector2.Distance(outer[i - 1], outerPoint);
                    innerAlongMeters += Vector2.Distance(inner[i - 1], innerPoint);
                }

                // U = 0 is the FLAT EDGE on the road side, not the mesh edge, and it grows toward
                // the lot. Two reasons, both of which the mesh edge gets wrong:
                //
                // 1. The mesh edge is invisible. RoadOverlapMeters tucks the road-side base under the
                //    road mesh by design, so nothing on screen marks it - every texture tweak would be
                //    measured from a buried line. The flat edge is where the kerb face ends and the
                //    walkable slab begins, which is the datum a pavement texture actually wants.
                // 2. It decouples the texture from the bevel. The kerb curve occupies stationBevel of
                //    across-distance; anchored at the mesh edge, that curve sat BETWEEN the datum and
                //    every feature, so changing proceduralSidewalkBevelWidthMeters slid the drain
                //    strip along the pavement. Anchored here, a feature's distance from the visible
                //    edge does not move when the bevel changes.
                //
                // The kerb face therefore takes NEGATIVE U and wraps. It is a 0.30 m steep drop that
                // faces the road, and no surface anyone reads.
                // V IS THE MID-SURFACE DISTANCE ALONG THE BAND, not the road edge's distance shared by
                // both sides and not each side's own distance. A curved band is an annulus, and no single
                // rectangular along coordinate is an isometry on one: each side's own V shears every
                // across line (measured on a 10 m / 12.5 m corner: local stretch 0.446..2.249), while
                // one edge's V stretches the other by the radius ratio (the old road-edge datum put the
                // lot edge at 0.8197 of world scale). The mean is symmetric and keeps every across line
                // at constant V: measured 0.9221 (lot edge) .. 1.1221 (road edge) on that corner, and
                // exactly 1.000 on a straight band, where both edges are the same length.
                var uvAlong = (alongMeters + innerAlongMeters) * 0.5f / tile;
                var uvRoadTop = 0f;
                var uvRoadBase = -stationBevel / tile;
                var uvLotTop = (bandWidth - 2f * stationBevel) / tile;
                var uvLotBase = (bandWidth - stationBevel) / tile;

                // LOT side (innerPoint is the lot-facing edge - see PlaceBlockRing, which insets
                // this ring the FURTHER of the two). sin() rises steeply out of the base and
                // flattens into the slab top, so the face reads as a solid drop with a rolled top
                // edge rather than a long shallow ramp.
                for (var k = 0; k <= KerbCurveSegments; k++)
                {
                    var t = k / (float)KerbCurveSegments;
                    var x = Mathf.Lerp(innerPoint.x, innerTopPoint.x, t);
                    var z = Mathf.Lerp(innerPoint.y, innerTopPoint.y, t);
                    var y = Mathf.LerpUnclamped(innerBaseY, innerTopY, Mathf.Sin(t * Mathf.PI * 0.5f));
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(Mathf.Lerp(uvLotBase, uvLotTop, t), uvAlong));
                }

                // ROAD side (outerPoint is the road-facing edge - the ring inset the SHALLOWER of
                // the two). This is the KERB, and it is drawn as a real kerb section rather than as
                // a curve: a vertical face up from the base, then a 45 degree arris onto the top.
                //
                // The previous profile used 1 - cos(), which left the top flat first and steepened
                // toward the base. That is a correct description of a rolled ramp and a wrong
                // description of a kerb: measured on the built mesh it produced a 35 degree slope
                // across the whole bevel with no vertical face and no edge, so there was no arris
                // for a highlight to catch and the pavement edge read as a shallow bank.
                //
                // The face and arris widths are clamped together rather than independently: on a
                // narrow band the two could otherwise sum past stationBevel and fold the profile
                // back on itself.
                var faceW = Mathf.Min(KerbFaceThicknessMeters, stationBevel * 0.5f);
                var arrisW = Mathf.Min(KerbArrisMeters, stationBevel - faceW);
                // ONE FEWER point than the lot side, and that is deliberate. The lot loop emits k = 0..S
                // inclusive (the LOT-side slab-top edge) and this loop emits k = 0..S-2 (the road-side
                // top edge, the arris and the base), so the ring is (S+1) + (S-1) = 2S. The two loops do
                // NOT share a vertex - their end points are the two different edges of the slab top -
                // which is why BeveledBandProfilePoints is 2S and not 2S+1. Emitting a fourth point
                // here would duplicate the base and produce the zero-area quad this loop was shortened
                // to avoid.
                for (var k = 0; k < KerbCurveSegments - 1; k++)
                {
                    // Fractions of the bevel, in the order the profile is swept outward from the
                    // slab: back down the horizontal run, through the arris, then the vertical face.
                    float frac, yFrac;
                    switch (k)
                    {
                        case 0:
                            frac = (faceW + arrisW) / stationBevel;
                            yFrac = 1f;
                            break;
                        case 1:
                            frac = faceW / stationBevel;
                            yFrac = (stationBevel - arrisW - faceW) / stationBevel;
                            break;
                        default:
                            frac = 0f;
                            yFrac = 0f;
                            break;
                    }

                    var x = Mathf.Lerp(outerPoint.x, outerTopPoint.x, frac);
                    var z = Mathf.Lerp(outerPoint.y, outerTopPoint.y, frac);
                    var y = Mathf.LerpUnclamped(outerBaseY, outerTopY, yFrac);
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(Mathf.Lerp(uvRoadBase, uvRoadTop, frac), uvAlong));
                }
            }

            if (verts.Count < BeveledBandProfilePoints * 2)
                return false;

            // The slab top gets its own vertices and its own triangles. See AppendBandTriangles.
            AppendBandTriangles(verts, uvs, tris);

            outVerts = verts;
            outUvs = uvs;
            outTris = tris;
            return true;
        }

        /// <summary>
        ///     How far into a driveway crossing a station sits, 0 at the ends of the crossing and 1 at its
        ///     centre.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         THE CROSSING IS CENTRED ON THE DRIVEWAY PAINT AND IS <paramref name="lengthMultiplier" />
        ///         PAINT-WIDTHS LONG. At 1.0 the pavement is back to full height exactly at the paint's
        ///         edges; at 3.0 the same dish is stretched to three times that, so the dip is gentler and
        ///         reaches full height one paint-width either side of the driveway. The deepest point stays
        ///         on the driveway's centre line either way, because the window is widened symmetrically.
        ///     </para>
        ///     <para>
        ///         The falloff is a raised cosine, so the profile leaves the end and arrives at the centre
        ///         with ZERO slope. A straight tent would meet itself in a crease down the middle of the
        ///         driveway, which reads as a drainage channel rather than an apron.
        ///     </para>
        ///     <para>
        ///         The rect test is TWO-DIMENSIONAL on purpose. Testing only the along-street coordinate
        ///         would dip the band on the far side of the block, whose along-coordinates overlap the
        ///         near side's - so a driveway on the south frontage would also flatten the north
        ///         pavement. The rect's across-axis covers the pavement because
        ///         <see cref="SidewalkDrivewayCrossing"/> expands it outward at capture time, and that
        ///         axis is deliberately NOT widened here: a longer dip must not reach further into the
        ///         street or the lot.
        ///     </para>
        ///     <para>
        ///         Overlapping crossings take the MAXIMUM rather than summing, so driveways closer together
        ///         than one crossing length do not compound into a hole.
        ///     </para>
        /// </remarks>
        private static float ResolveCrossingFactor(
            Vector2 station, IReadOnlyList<SidewalkDrivewayCrossing> crossings, float lengthMultiplier)
        {
            if (crossings == null || crossings.Count == 0)
                return 0f;

            var best = 0f;
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                var bounds = crossing.BoundsXZ;
                var alongX = crossing.RampAlongX;

                var across = alongX ? station.y : station.x;
                if (across < (alongX ? bounds.yMin : bounds.xMin) ||
                    across > (alongX ? bounds.yMax : bounds.xMax))
                    continue;

                var along = alongX ? station.x : station.y;
                var alongMin = alongX ? bounds.xMin : bounds.yMin;
                var alongMax = alongX ? bounds.xMax : bounds.yMax;
                var width = alongMax - alongMin;
                if (width <= 0.01f)
                    continue;

                // Widened about the paint's centre line, so the deepest point never leaves the driveway.
                var centre = (alongMin + alongMax) * 0.5f;
                var half = width * 0.5f * Mathf.Max(1f, lengthMultiplier);
                if (along < centre - half || along > centre + half)
                    continue;

                var u = (along - (centre - half)) / (2f * half);
                var factor = 0.5f * (1f - Mathf.Cos(u * 2f * Mathf.PI));
                if (factor > best)
                    best = factor;
            }

            return Mathf.Clamp01(best);
        }

        /// <summary>
        ///     Which of the requested ends can actually ramp, and how long each ramp may be.
        /// </summary>
        /// <remarks>
        ///     The request is taken at face value - the caller is the only thing that knows where the cuts
        ///     are - but it is still bounded here. The ramp is capped at 40% of the band so a short span
        ///     cannot have its two ends meet in the middle and pinch the slab to nothing.
        /// </remarks>
        private static BandRampEnds ResolveEndBevel(
            List<Vector2> outer,
            float endBevelMeters,
            BandRampEnds requested,
            out float totalLength,
            out float rampLength)
        {
            totalLength = 0f;
            rampLength = 0f;
            if (requested == BandRampEnds.None || endBevelMeters <= 0f || outer == null || outer.Count < 3)
                return BandRampEnds.None;

            // Along-distance is accumulated with the same loop the sweep uses, so the two agree exactly.
            var cumulative = new float[outer.Count];
            for (var i = 1; i < outer.Count; i++)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(outer[i - 1], outer[i]);
            totalLength = cumulative[outer.Count - 1];

            rampLength = Mathf.Min(endBevelMeters, totalLength * 0.4f);
            return rampLength > 0.01f ? requested : BandRampEnds.None;
        }

        private static bool TryPrepareMatchedBandPolylines(
            List<Vector2> outerPolyline,
            List<Vector2> innerPolyline,
            out List<Vector2> outer,
            out List<Vector2> inner,
            out float avgWidth)
        {
            outer = null;
            inner = null;
            avgWidth = 0f;
            if (outerPolyline == null || innerPolyline == null || outerPolyline.Count < 2 ||
                innerPolyline.Count < 2)
                return false;

            for (var i = 0; i < outerPolyline.Count; i++)
            {
                var innerIdx = Mathf.Min(i, innerPolyline.Count - 1);
                avgWidth += Vector2.Distance(outerPolyline[i], innerPolyline[innerIdx]);
            }

            avgWidth /= outerPolyline.Count;
            if (avgWidth < 0.25f)
                return false;

            var step = Mathf.Clamp(avgWidth * 0.25f, 0.75f, 2f);
            outer = ResamplePolyline(outerPolyline, step);
            inner = ResamplePolyline(innerPolyline, step);
            if (outer.Count < 2 || inner.Count < 2)
                return false;

            if (outer.Count != inner.Count)
            {
                var target = Mathf.Max(outer.Count, inner.Count);
                outer = ResamplePolylineUniformCount(outer, target);
                inner = ResamplePolylineUniformCount(inner, target);
            }

            return outer.Count >= 2 && inner.Count >= 2;
        }

        private static void AddQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
            tris.Add(a);
            tris.Add(c);
            tris.Add(d);
        }
    }
}
