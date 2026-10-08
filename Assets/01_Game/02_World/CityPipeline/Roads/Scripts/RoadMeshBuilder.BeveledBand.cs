using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Beveled sidewalk/curb band meshes between two polylines (inner road edge, outer lot edge).
    /// </summary>
    public static partial class RoadMeshBuilder
    {
        /// <summary>
        ///     Segments per curved edge. Both kerb edges are curved: the road side drops steeply off
        ///     the slab (a solid curb face with the roll at the top), the lot side rolls away gently.
        ///     Three per side keeps the profile at seven points, which matters because this band is
        ///     the single largest mesh in the world.
        /// </summary>
        private const int KerbCurveSegments = 3;

        private const int BeveledBandProfilePoints = 2 * KerbCurveSegments + 1;

        internal static Mesh BuildBeveledBandMeshBetweenPolylines(
            List<Vector2> outerPolyline,
            List<Vector2> innerPolyline,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile,
            float bevelWidthMeters,
            float topLiftMeters,
            float outerEdgeDropMeters,
            float baseHeightMeters = -0.02f)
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
