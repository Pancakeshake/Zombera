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

        /// <summary>
        ///     Segments per curved edge. Both kerb edges are curved: the road side drops steeply off
        ///     the slab (a solid curb face with the roll at the top), the lot side rolls away gently.
        ///     Three per side keeps the profile at seven points, which matters because this band is
        ///     the single largest mesh in the world.
        /// </summary>
        private const int KerbCurveSegments = 3;

        private const int BeveledBandProfilePoints = 2 * KerbCurveSegments + 1;

        /// <summary>
        ///     How much of the crown is squashed away at the centre of a driveway crossing. Capped
        ///     below 1 so the crossing stays a surface rather than collapsing the profile.
        /// </summary>
        private const float MinCrossingCrownScale = 0.05f;

        /// <summary>
        ///     Stations last squashed by a driveway crossing. A diagnostic, and the only way to tell
        ///     "the crossings never reached the band" apart from "they reached it and landed between
        ///     stations" — both of which render as a flat pavement. Reset by the caller.
        /// </summary>
        public static int LastCrossingStationsDipped;

        internal static Mesh BuildBeveledBandMeshBetweenPolylines(
            List<Vector2> outerPolyline,
            List<Vector2> innerPolyline,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile,
            float bevelWidthMeters,
            float topLiftMeters,
            float outerEdgeDropMeters,
            float baseHeightMeters = -0.02f,
            float endBevelMeters = 0f,
            BandRampEnds rampEnds = BandRampEnds.None,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings = null,
            float sampleLiftMeters = 0f,
            float crossingTopOffsetMeters = 0f,
            float crossingLengthMultiplier = 1f)
        {
            if (!TryPrepareMatchedBandPolylines(outerPolyline, innerPolyline, out var outer, out var inner, out var avgWidth))
                return null;
            if (sampleHeight == null)
                return null;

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

                // DRIVEWAY CROSSING. A dropped kerb: the pavement carries on across the driveway but its
                // crown comes down to the crossing, so a vehicle has no step to climb. Applied as a
                // uniform squash of the WHOLE profile about its buried base rather than by lowering the
                // two flat-top points - lowering only those leaves the roll points standing above the new
                // crown and carves a groove down the middle of the walk.
                var crownScale = 1f;
                if (crossings != null)
                {
                    var factor = ResolveCrossingFactor(
                        (innerPoint + outerPoint) * 0.5f, crossings, crossingLengthMultiplier);
                    if (factor > 0f)
                    {
                        var crownBaseY = Mathf.Min(innerBaseY, outerBaseY);
                        var crownTopY = Mathf.Max(innerTopY, outerTopY);
                        var target = stationTerrainY + crossingTopOffsetMeters;
                        var scale = Mathf.Clamp(
                            (target - crownBaseY) / Mathf.Max(crownTopY - crownBaseY, 0.01f),
                            MinCrossingCrownScale, 1f);
                        crownScale = Mathf.Lerp(1f, scale, factor);
                    }
                }

                if (crownScale < 1f)
                {
                    LastCrossingStationsDipped++;
                    var crownBase = Mathf.Min(innerBaseY, outerBaseY);
                    innerBaseY = crownBase + (innerBaseY - crownBase) * crownScale;
                    outerBaseY = crownBase + (outerBaseY - crownBase) * crownScale;
                    innerTopY = crownBase + (innerTopY - crownBase) * crownScale;
                    outerTopY = crownBase + (outerTopY - crownBase) * crownScale;
                }

                if (i > 0)
                    alongMeters += Vector2.Distance(outer[i - 1], outerPoint);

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
                var uvAlong = alongMeters / tile;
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
                // the two). 1 - cos() leaves the top flat first and steepens toward the base, which
                // is the gentle roll-away the road edge wants.
                for (var k = 1; k <= KerbCurveSegments; k++)
                {
                    var t = k / (float)KerbCurveSegments;
                    var x = Mathf.Lerp(outerTopPoint.x, outerPoint.x, t);
                    var z = Mathf.Lerp(outerTopPoint.y, outerPoint.y, t);
                    var y = Mathf.LerpUnclamped(outerTopY, outerBaseY, 1f - Mathf.Cos(t * Mathf.PI * 0.5f));
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(Mathf.Lerp(uvRoadTop, uvRoadBase, t), uvAlong));
                }
            }

            if (verts.Count < BeveledBandProfilePoints * 2)
                return null;

            var ringCount = verts.Count / BeveledBandProfilePoints;
            for (var i = 0; i < ringCount - 1; i++)
            {
                var i0 = i * BeveledBandProfilePoints;
                var i1 = (i + 1) * BeveledBandProfilePoints;
                for (var k = 0; k < BeveledBandProfilePoints - 1; k++)
                    AddQuad(tris, i0 + k, i0 + k + 1, i1 + k + 1, i1 + k);
            }

            var mesh = new Mesh { name = "BeveledSidewalkBand" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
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
