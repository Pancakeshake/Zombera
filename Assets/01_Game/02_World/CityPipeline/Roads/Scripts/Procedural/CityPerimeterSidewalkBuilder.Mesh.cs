using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The perimeter band's resolved parameters, its run flush, and the small shared geometry helpers.
    /// </summary>
    /// <remarks>
    ///     Split out of <c>CityPerimeterSidewalkBuilder</c> when per-city partitioning took that file past
    ///     its length budget. Nothing here is new: the params struct is the set of locals the build loop
    ///     used to carry, bundled so it can travel to the per-block and per-edge helpers, and everything
    ///     else was already a helper in the builder.
    /// </remarks>
    internal static partial class CityPerimeterSidewalkBuilder
    {
        private const float SharedEdgeEpsilonMeters = 0.5f;
        private const float MinEdgeSpanMeters = 1f;

        /// <summary>
        ///     Everything the perimeter band mesher needs that comes from <see cref="RoadNetworkSettings" />,
        ///     resolved once per build and bundled rather than passed as fifteen positional arguments.
        /// </summary>
        private struct PerimeterBandParams
        {
            public Transform SidewalkRoot;
            public Transform NetworkRoot;
            public Material Material;
            public IReadOnlyList<CityPerimeterSidewalkJunctionGapUtility.HighwayExitGap> HighwayExitGaps;
            public float DistrictInset;
            public float RoadHalf;
            public float BandWidth;
            public float Lift;
            public float SampleLiftMeters;
            public float BevelWidth;
            public float OuterEdgeDrop;
            public float EndBevel;
            public float BaseDepth;
            public float UvTile;
        }

        /// <summary>
        ///     Splits one collected run at the highway exit gaps and emits each surviving span, ramping the
        ///     ends the highway has taken the pavement away at.
        /// </summary>
        private static int FlushRun(
            Transform parent,
            int blockId,
            int stripIndex,
            List<Vector2> spanRun,
            Vector2 cityCenter,
            IReadOnlyList<RoadPolyline> roads,
            in PerimeterBandParams band,
            Func<Vector2, float> resolveHeight,
            RoadMeshBuilder.BandRampEnds runEnds,
            ProceduralLayerMeshAccumulator accumulator,
            ProceduralSiteKey siteKey)
        {
            if (spanRun.Count < 2)
            {
                spanRun.Clear();
                return 0;
            }

            DedupeConsecutive(spanRun);
            var spans = CityPerimeterSidewalkSpanSplitter.SplitAtHighwayExitGaps(
                spanRun, band.HighwayExitGaps, cityCenter, roads, band.RoadHalf,
                band.RoadHalf + band.BandWidth);

            LogSpanDiagnostics(spanRun, spans, runEnds, in band);
            spanRun.Clear();
            var placed = 0;

            for (var s = 0; s < spans.Count; s++)
            {
                var span = spans[s];
                if (span == null || span.Count < 2 || PolylineLength(span) < MinEdgeSpanMeters)
                    continue;

                if (!BuildExteriorSidewalkBand(
                        parent,
                        $"Sidewalk_Perimeter_{blockId}_{stripIndex}_{s}",
                        span,
                        cityCenter,
                        in band,
                        resolveHeight,
                        ResolveSpanRampEnds(runEnds, s, spans.Count),
                        accumulator,
                        siteKey))
                    continue;

                placed++;
            }

            return placed;
        }

        /// <summary>
        ///     A run the splitter divided is CUT at the division, so an interior boundary always ramps even
        ///     though the run's own two ends may not be cuts at all.
        /// </summary>
        private static RoadMeshBuilder.BandRampEnds ResolveSpanRampEnds(
            RoadMeshBuilder.BandRampEnds runEnds,
            int spanIndex,
            int spanCount)
        {
            var ends = RoadMeshBuilder.BandRampEnds.None;
            ends |= spanIndex == 0
                ? runEnds & RoadMeshBuilder.BandRampEnds.Start
                : RoadMeshBuilder.BandRampEnds.Start;
            ends |= spanIndex == spanCount - 1
                ? runEnds & RoadMeshBuilder.BandRampEnds.End
                : RoadMeshBuilder.BandRampEnds.End;
            return ends;
        }

        /// <summary>
        ///     Diagnostic, deliberately kept: two earlier attempts at this cut measured as exact no-ops and
        ///     there was no way to distinguish "the fix did not help" from "the code never ran". considered
        ///     == 0 means no highway gap reached this span; considered &gt; 0 with applied == 0 means the
        ///     anchor matching failed for it.
        /// </summary>
        private static void LogSpanDiagnostics(
            List<Vector2> spanRun,
            IReadOnlyList<List<Vector2>> spans,
            RoadMeshBuilder.BandRampEnds runEnds,
            in PerimeterBandParams band)
        {
            if (CityPerimeterSidewalkSpanSplitter.LastGapsConsidered <= 0 && spanRun.Count <= 8)
                return;

            Debug.Log("[PerimeterSidewalk] span from " + spanRun.Count + " pts -> " + spans.Count +
                      " sub-span(s); highway gaps considered=" +
                      CityPerimeterSidewalkSpanSplitter.LastGapsConsidered +
                      " applied=" + CityPerimeterSidewalkSpanSplitter.LastGapsApplied +
                      " cuts=[" + string.Join(", ", CityPerimeterSidewalkSpanSplitter.LastCuts) +
                      "] reject=[" + CityPerimeterBandGeometry.LastReject +
                      " swept=" + CityPerimeterBandGeometry.LastSwept +
                      " hits=" + CityPerimeterBandGeometry.LastHits + "]" +
                      "  roadHalf=" + band.RoadHalf.ToString("F2") +
                      " bandWidth=" + band.BandWidth.ToString("F2") +
                      " rampEnds=" + runEnds);
        }

        private static bool BuildExteriorSidewalkBand(
            Transform parent,
            string objectName,
            IReadOnlyList<Vector2> span,
            Vector2 cityCenter,
            in PerimeterBandParams band,
            Func<Vector2, float> resolveHeight,
            RoadMeshBuilder.BandRampEnds rampEnds,
            ProceduralLayerMeshAccumulator accumulator,
            ProceduralSiteKey siteKey)
        {
            var inner = new List<Vector2>(span.Count);
            var outer = new List<Vector2>(span.Count);
            for (var i = 0; i < span.Count; i++)
            {
                var prev = span[Mathf.Max(0, i - 1)];
                var next = span[Mathf.Min(span.Count - 1, i + 1)];
                var outward = ResolveOutwardNormal(prev, next, cityCenter);
                inner.Add(span[i] + outward * band.RoadHalf);
                outer.Add(span[i] + outward * (band.RoadHalf + band.BandWidth));
            }

            float SampleBase(Vector2 xz) => resolveHeight(xz);
            var mesh = RoadMeshBuilder.BuildBeveledBandMeshBetweenPolylines(
                outer, inner, SampleBase, band.UvTile, band.BevelWidth, band.Lift, band.OuterEdgeDrop,
                baseHeightMeters: band.BaseDepth, endBevelMeters: band.EndBevel, rampEnds: rampEnds,
                sampleLiftMeters: band.SampleLiftMeters);
            if (mesh == null)
                return false;

            return ProceduralMeshEmitUtility.Emit(
                parent,
                ProceduralRoadNetworkNames.Sidewalks,
                objectName,
                mesh,
                band.Material,
                accumulator,
                siteKey);
        }

        /// <summary>
        ///     Which ends of this run are CUT - that is, which of them the highway has taken the pavement
        ///     away at - and should therefore ramp down into the ground.
        /// </summary>
        /// <remarks>
        ///     Measured against the built band rather than inferred from the block layout. The pavement is
        ///     ALREADY interrupted where a carriageway crosses it - the block layout leaves a hole there,
        ///     which is why the cut needed no new geometry - so the run ends abutting that hole are its cut
        ///     ends. On the bench that is the north perimeter strip, covered from X -100 to -40 and again
        ///     from -30 to +19, with a 9 m hole between. Exactly two ends qualify, and nothing else ramps.
        /// </remarks>
        private static RoadMeshBuilder.BandRampEnds ResolveRunRampEnds(
            List<Vector2> run,
            Vector2 cityCenter,
            IReadOnlyList<RoadPolyline> roads,
            float roadHalf,
            float bandWidth)
        {
            var ends = RoadMeshBuilder.BandRampEnds.None;
            if (run.Count < 2)
                return ends;

            if (IsRunEndAtHighway(run, 0, cityCenter, roads, roadHalf, bandWidth))
                ends |= RoadMeshBuilder.BandRampEnds.Start;
            if (IsRunEndAtHighway(run, run.Count - 1, cityCenter, roads, roadHalf, bandWidth))
                ends |= RoadMeshBuilder.BandRampEnds.End;

            return ends;
        }

        private static bool IsRunEndAtHighway(
            List<Vector2> run,
            int index,
            Vector2 cityCenter,
            IReadOnlyList<RoadPolyline> roads,
            float roadHalf,
            float bandWidth)
        {
            var prev = run[Mathf.Max(0, index - 1)];
            var next = run[Mathf.Min(run.Count - 1, index + 1)];
            var outward = ResolveOutwardNormal(prev, next, cityCenter);
            return CityPerimeterSidewalkHighwayCapUtility.IsBandAtHighway(
                run[index], outward, roadHalf, roadHalf + bandWidth, roads);
        }

        private static bool HasExteriorEdge(
            Rect cellRect,
            IReadOnlyList<Vector2> cellOutline,
            IReadOnlyList<CityNamedArea> blocks,
            CityNamedArea block,
            float districtInset)
        {
            for (var e = 0; e < cellOutline.Count; e++)
            {
                var a = cellOutline[e];
                var b = cellOutline[(e + 1) % cellOutline.Count];
                if (IsExteriorCellEdge(cellRect, a, b, blocks, block, districtInset))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     The ring rectangle this block's cell occupies: the lot rect grown back out by the district
        ///     inset, with its ring corners filleted on the ROAD's corner arcs.
        /// </summary>
        /// <remarks>
        ///     The fillet has to clear <c>arterialCornerRadius</c>, so the cell rect is grown on the sides
        ///     opposite the rounded corners first. Without that the fillet is clamped to half the cell's
        ///     smaller span, which slides the corner arc centre off the road's and leaves this band not
        ///     following the road — the same fault the block band had.
        /// </remarks>
        private static List<Vector2> BuildCellOutline(CityNamedArea block, float districtInset)
        {
            var cellRect = ExpandRect(block.boundsXZ, districtInset);
            if (!block.HasRoundedOutline)
            {
                return CityNamedAreaOutlineBuilder.BuildMeshOutline(
                    cellRect, CityBlockCornerMask.None, 0f, 0f);
            }

            var filletRect = CityNamedAreaOutlineBuilder.ExpandRectForRoundedCorners(
                cellRect, block.roundedCorners, block.arterialCornerRadiusMeters);
            var fillet = CityNamedAreaOutlineBuilder.ResolveFilletRadius(
                filletRect, block.arterialCornerRadiusMeters, 0f);

            return CityNamedAreaOutlineBuilder.BuildRingCornerOutline(
                filletRect,
                block.roundedCorners,
                block.arterialCornerRadiusMeters,
                0f,
                CityNamedAreaOutlineBuilder.ResolveArcSegmentCount(Mathf.PI * 0.5f * fillet));
        }

        private static bool IsExteriorCellEdge(
            Rect cellRect,
            Vector2 edgeStart,
            Vector2 edgeEnd,
            IReadOnlyList<CityNamedArea> blocks,
            CityNamedArea self,
            float districtInset)
        {
            if (blocks == null)
                return true;

            for (var i = 0; i < blocks.Count; i++)
            {
                var other = blocks[i];
                if (!IsSameCity(self, other))
                    continue;

                var otherCell = ExpandRect(other.boundsXZ, districtInset);
                if (CityBlockEdgeAdjacencyUtility.IsSharedStreetBlockEdge(
                        cellRect, otherCell, edgeStart, edgeEnd, SharedEdgeEpsilonMeters))
                    return false;
            }

            return true;
        }

        private static Vector2 ResolveOutwardNormal(Vector2 edgeStart, Vector2 edgeEnd, Vector2 cityCenter)
        {
            var tangent = (edgeEnd - edgeStart).normalized;
            if (tangent.sqrMagnitude < 0.0001f)
                return Vector2.up;

            var left = new Vector2(-tangent.y, tangent.x);
            var right = new Vector2(tangent.y, -tangent.x);
            var mid = (edgeStart + edgeEnd) * 0.5f;
            var toCenter = cityCenter - mid;
            if (toCenter.sqrMagnitude < 0.0001f)
                return -left;

            var inward = Vector2.Dot(left, toCenter) >= Vector2.Dot(right, toCenter) ? left : right;
            return -inward;
        }

        private static bool IsSameCity(CityNamedArea a, CityNamedArea b) =>
            (a.cityCenterXZ - b.cityCenterXZ).sqrMagnitude < 1f;

        private static void AppendPoint(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && (run[^1] - point).sqrMagnitude < 0.0001f)
                return;
            run.Add(point);
        }

        private static void DedupeConsecutive(List<Vector2> points)
        {
            for (var i = points.Count - 1; i > 0; i--)
            {
                if ((points[i] - points[i - 1]).sqrMagnitude < 0.0001f)
                    points.RemoveAt(i);
            }
        }

        private static float PolylineLength(IReadOnlyList<Vector2> polyline)
        {
            var length = 0f;
            for (var i = 1; i < polyline.Count; i++)
                length += Vector2.Distance(polyline[i - 1], polyline[i]);
            return length;
        }

        private static float ResolveRoadHalfWidth(RoadNetworkSettings settings)
        {
            var width = settings != null ? settings.ResolveWidthMeters(RoadClass.Local) : 6f;
            return Mathf.Max(1.5f, width * 0.5f);
        }

        private static Rect ExpandRect(Rect rect, float padding) =>
            Rect.MinMaxRect(
                rect.xMin - padding,
                rect.yMin - padding,
                rect.xMax + padding,
                rect.yMax + padding);

        private static Material ResolveSidewalkMaterial(RoadNetworkSettings settings)
        {
            if (settings.sidewalkMaterial != null)
                return settings.sidewalkMaterial;
            if (settings.kerbMaterial != null)
                return settings.kerbMaterial;

#if UNITY_EDITOR
            var material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                RoadKitPrefabs.DefaultLotSidewalkConcreteMaterialPath);
            if (material != null)
                return material;
#endif
            return CityFootpathPlacer.ResolveFootpathMaterialForSettings(settings);
        }

        private static Transform EnsureChildFolder(Transform parent, string folderName)
        {
            var existing = parent.Find(folderName);
            if (existing != null)
                return existing;

            var folder = new GameObject(folderName);
            folder.transform.SetParent(parent, false);
            return folder.transform;
        }
    }
}
