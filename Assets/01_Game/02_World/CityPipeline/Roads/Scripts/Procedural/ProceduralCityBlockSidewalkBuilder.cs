using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Fills city block cells with sidewalk rings that follow the same rounded outlines as
    ///     named district areas.
    /// </summary>
    public static partial class ProceduralCityBlockSidewalkBuilder
    {
        private const float MinBandSpanMeters = 0.25f;

        /// <summary>
        ///     TEMPORARY ISOLATION SWITCH. Set true to suppress block sidewalks entirely so a measurement
        ///     can attribute offending sidewalk geometry to THIS builder or to
        ///     <see cref="CityPerimeterSidewalkBuilder"/>. The two emit into one merged mesh, so object
        ///     identity is lost after the accumulator runs and there is otherwise no way to tell them
        ///     apart. Remove once the attribution is settled.
        /// </summary>
        internal static bool SuppressForIsolation;


        public static int Build(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator = null,
            IReadOnlyList<SidewalkDrivewayCrossing> drivewayCrossings = null,
            float sampleLiftMeters = 0f,
            RoadJunctionPlan junctionPlan = null)
        {
            return BuildBySite(
                networkRoot, blocks, roads, settings, resolveHeight, null, accumulator, drivewayCrossings,
                sampleLiftMeters, junctionPlan);
        }

        /// <summary>
        ///     Per-city build: every block is appended under the city in <paramref name="siteKeys" />, so
        ///     combine mode produces one sidewalk mesh per city rather than one for the world.
        /// </summary>
        /// <remarks>
        ///     <paramref name="siteKeys" /> must be parallel to <paramref name="blocks" /> — index i is the
        ///     city of block i. Null, or a null entry, appends that block to the city-less layer, which is
        ///     what <see cref="Build" /> relies on.
        /// </remarks>
        public static int BuildBySite(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight,
            IReadOnlyList<ProceduralSiteKey> siteKeys,
            ProceduralLayerMeshAccumulator accumulator,
            IReadOnlyList<SidewalkDrivewayCrossing> drivewayCrossings,
            float sampleLiftMeters,
            RoadJunctionPlan junctionPlan = null)
        {
            if (!TryResolveBuildInputs(networkRoot, blocks, settings, out var sidewalkRoot, out var material))
                return 0;

            var band = BandBuildParams.FromSettings(settings, sampleLiftMeters);
            return BuildInto(
                sidewalkRoot, blocks, roads, material, resolveHeight, accumulator, in band,
                drivewayCrossings, siteKeys, junctionPlan);
        }

        /// <summary>
        ///     Resolves the sidewalk folder and material, returning false when either the settings forbid
        ///     sidewalk meshes or the material cannot be resolved. Shared by both entry points so the
        ///     "material missing" warning is emitted exactly once per build.
        /// </summary>
        private static bool TryResolveBuildInputs(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            RoadNetworkSettings settings,
            out Transform sidewalkRoot,
            out Material material)
        {
            sidewalkRoot = null;
            material = null;

            if (SuppressForIsolation)
                return false;
            if (networkRoot == null || blocks == null || blocks.Count == 0 || settings == null)
                return false;
            if (!settings.spawnProceduralSidewalkMeshes)
                return false;

            material = ResolveSidewalkMaterial(settings);
            if (material == null)
            {
                Debug.LogWarning(
                    "[ProceduralCityBlockSidewalkBuilder] Sidewalk material missing — skipping block sidewalks.",
                    networkRoot);
                return false;
            }

            sidewalkRoot = EnsureChildFolder(networkRoot, ProceduralRoadNetworkNames.Sidewalks);
            return true;
        }

        /// <summary>
        ///     The <c>Sidewalks</c> folder, created if absent. Both sidewalk builders hang their output off
        ///     it, and so does <c>CitySidewalkSitePartitioner</c>, which needs it before either runs.
        /// </summary>
        public static Transform EnsureSidewalkRoot(Transform networkRoot) =>
            networkRoot != null ? EnsureChildFolder(networkRoot, ProceduralRoadNetworkNames.Sidewalks) : null;

        private static int BuildInto(
            Transform sidewalkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            Material material,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator,
            in BandBuildParams band,
            IReadOnlyList<SidewalkDrivewayCrossing> drivewayCrossings,
            IReadOnlyList<ProceduralSiteKey> siteKeys,
            RoadJunctionPlan junctionPlan)
        {
            if (resolveHeight == null)
                return 0;

            // Driveway crossings - each one dishes the band down across the driveway so a vehicle has no
            // step to climb between the carriageway and the lot. Off, or with none collected, every band
            // is built flat exactly as before.
            var crossings = band.CrossingsEnabled ? drivewayCrossings : null;
            if (crossings != null && crossings.Count == 0)
                crossings = null;

            ResetDiagnostics();
            BlockBandRoadClipper.ResetDiagnostics();
            RoadMeshBuilder.LastCrossingStationsDipped = 0;
            LastCrossingsOffered = crossings?.Count ?? 0;

            // Published for diagnostics: this is the exact list the band is built from, so it is the right
            // thing to read back when asking why one corner's band differs from another's.
            LastBlocksBuilt = blocks;
            LastRoadsBuilt = roads;

            var placed = 0;
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (block.boundsXZ.width < MinBandSpanMeters || block.boundsXZ.height < MinBandSpanMeters)
                    continue;

                var emitted = PlaceBlockRing(
                    sidewalkRoot, block, roads, material, resolveHeight, accumulator, in band, crossings,
                    ResolveSiteKey(siteKeys, i), junctionPlan);
                placed += emitted;
                if (emitted > 0)
                    LastBlocksPlaced++;
            }

            LogBandSummary(blocks, band.BandWidth);
            return placed;
        }

        private static ProceduralSiteKey ResolveSiteKey(IReadOnlyList<ProceduralSiteKey> siteKeys, int index)
        {
            if (siteKeys == null || index < 0 || index >= siteKeys.Count)
                return default;
            return siteKeys[index];
        }

        private static void LogBandSummary(IReadOnlyList<CityNamedArea> blocks, float bandWidth)
        {
            // Diagnostic, deliberately kept. "The outer ring is not the inner ring offset by the band width"
            // and "the band pinches at the bend" are different faults with different fixes, and neither is
            // visible from a vertex count. bandMin, bandMax and bandNominal should all read the same number;
            // worstWidthSpread is their greatest disagreement, so 0.000 means every block's band is exactly
            // its nominal width all the way round, corners included.
            var summary = "[SidewalkBand] blocks rounded=" + LastRoundedBlocks +
                          " roadAligned=" + LastRoadAlignedRings +
                          " placed=" + LastBlocksPlaced +
                          " bandNominal=" + LastNominalBandWidthMeters.ToString("F2") + " m" +
                          " bandMin=" + LastMinBandWidthMeters.ToString("F2") + " m" +
                          " bandMax=" + LastMaxBandWidthMeters.ToString("F2") + " m" +
                          " worstWidthSpread=" +
                          LastWorstCornerConcentricityErrorMeters.ToString("F3") + " m" +
                          " (block " + LastWorstBlockId + ")" +
                          " bandsClipped=" + BlockBandRoadClipper.LastSpansRemoved +
                          " ringsTested=" + BlockBandRoadClipper.LastRingsTested +
                          " vertsInside=" + BlockBandRoadClipper.LastVerticesInside +
                          " deepestIn=" + BlockBandRoadClipper.LastWorstDepthMeters.ToString("F2") + " m" +
                          " countMismatch=" + BlockBandRoadClipper.LastCountMismatch +
                          " spans=" + BlockBandRoadClipper.LastOuterSpans + "/" +
                          BlockBandRoadClipper.LastInnerSpans +
                          " pairReject=" + BlockBandRoadClipper.LastPairRejections +
                          " crossings=" + LastCrossingsOffered +
                          " inRange=" + LastCrossingsInRange +
                          " crossingStations=" + RoadMeshBuilder.LastCrossingStationsDipped;
            Debug.Log(summary);

            // Also to a FILE. Debug.Log is the natural channel but the MCP console cache can be locked by a
            // stray process and then silently returns history with GAPS - the [SidewalkBand] line was lost
            // that way once already, and a missing line reads as "the builder never ran".
            WriteDiagnosticFile(summary, blocks, bandWidth);
        }

        private static void WriteDiagnosticFile(string summary, IReadOnlyList<CityNamedArea> blocks,
            float bandWidth)
        {
            try
            {
                var directory = System.IO.Path.Combine(
                    System.IO.Directory.GetCurrentDirectory(), "artifacts/junction-probe");
                System.IO.Directory.CreateDirectory(directory);

                var text = new System.Text.StringBuilder();
                text.AppendLine(summary);
                text.AppendLine();
                text.AppendLine("bandWidth         = " + bandWidth.ToString("F3"));
                text.AppendLine("bankMin / bandMax = " + LastMinBandWidthMeters.ToString("F3") + " / " +
                                LastMaxBandWidthMeters.ToString("F3"));
                text.AppendLine("blocks considered = " + (blocks?.Count ?? 0));
                text.AppendLine();
                text.AppendLine("bandMax should equal bandMin, and both should equal bandWidth: the outer ring");
                text.AppendLine("is the block outline offset outward by exactly one band width.");
                text.AppendLine();
                text.AppendLine("SAMPLED ROUNDED BLOCK (first one encountered)");
                text.AppendLine("  block id    = " + SampledBlockId + "  corners=" + SampledCorners);
                text.AppendLine("  boundsXZ    = X[" + SampledBounds.xMin.ToString("F3") + ".." +
                                SampledBounds.xMax.ToString("F3") + "] Z[" + SampledBounds.yMin.ToString("F3") +
                                ".." + SampledBounds.yMax.ToString("F3") + "]");
                text.AppendLine("  arc centre  = (" + SampledArcCentre.x.ToString("F3") + ", " +
                                SampledArcCentre.y.ToString("F3") + ")  fillet should be " +
                                SampledFilletRadius.ToString("F3"));
                text.AppendLine("  stored outline radius  min " + SampledOutlineMinRadius.ToString("F3") +
                                "  max " + SampledOutlineMaxRadius.ToString("F3"));
                text.AppendLine("  inner ring     radius  min " + SampledInnerMinRadius.ToString("F3") +
                                "  max " + SampledInnerMaxRadius.ToString("F3") + "   (should start at the fillet)");
                text.AppendLine("  outer ring     radius  min " + SampledOuterMinRadius.ToString("F3") +
                                "  max " + SampledOuterMaxRadius.ToString("F3") + "   (should start at fillet + band)");
                text.AppendLine();
                text.AppendLine("carriageway intrusion depth histogram (25 cm buckets past the road edge):");
                foreach (var pair in BlockBandRoadClipper.DepthBuckets)
                    text.AppendLine("  " + (pair.Key * 0.25f).ToString("F2").PadLeft(6) + " m : " + pair.Value);

                System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "band-summary.txt"), text.ToString());
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SidewalkBand] could not write band-summary.txt: " + exception.Message);
            }
        }

        private static int PlaceBlockRing(
            Transform parent,
            CityNamedArea block,
            IReadOnlyList<RoadPolyline> roads,
            Material material,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator,
            in BandBuildParams band,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            ProceduralSiteKey siteKey,
            RoadJunctionPlan junctionPlan)
        {
            // Driveways can dip the existing street bands but must not add a band along a field edge.
            var blockCrossings = FilterCrossingsToBlock(crossings, block.boundsXZ);
            if (block.OpenFrontage is { Length: > 0 })
                return PlaceOpenFrontageBands(parent, block, material, resolveHeight, accumulator,
                    in band, blockCrossings, siteKey, junctionPlan);

            if (!TryBuildBandRings(block, band.BandWidth, out var outerRing, out var innerRing))
                return 0;

            MeasureBand(block, band.DistrictInset, band.BandWidth, outerRing, innerRing);

            // Each ring produces its own run, and this is NOT a tidiness choice. The outward offset
            // inserts miter vertices at the joins, so the two rings do NOT come back with matching
            // counts. Pairing them index by index threw ArgumentOutOfRangeException; the mesher resamples
            // both to a common station count anyway (TryPrepareMatchedBandPolylines), so the runs only
            // need to describe the same closed loop, which they do.

            // Clip the band wherever it runs across a carriageway.
            //
            // A NOTE ON A PREVIOUS REVERSAL, kept because it was reasoned about wrongly. A road-crossing
            // cut was tried here before and reverted, on the argument that the band sits at districtInset
            // from its OWN road's centreline while that carriageway ends at roadHalf, so it is already
            // clear. That reasoning only covers a road running ALONG the block's edge. It misses a road
            // crossing the band, which the bench has: the bottom corners are closed by a diagonal arterial
            // that passes 6.66 m from the ring's corner-arc centre, i.e. inside the band's 20.6..23.0 m
            // corner arc, so the band was laid 44 m straight across the carriageway.
            if (BlockBandRoadClipper.TryClipToCarriageways(
                    outerRing, innerRing, roads, band.RoadHalf,
                    junctionPlan != null ? junctionPlan.JoinFills : null,
                    out var outerSpans, out var innerSpans))
            {
                var clipped = 0;
                for (var i = 0; i < outerSpans.Count; i++)
                    clipped += FlushClippedObliqueRun(
                        parent, block.id, outerSpans[i], innerSpans[i], material, resolveHeight, accumulator,
                        in band, blockCrossings, siteKey, junctionPlan, closed: false);
                return clipped;
            }

            return FlushClippedObliqueRun(
                parent, block.id, outerRing, innerRing, material, resolveHeight, accumulator, in band,
                blockCrossings, siteKey, junctionPlan, closed: true);
        }

        private static int FlushClippedObliqueRun(
            Transform parent, int blockId, List<Vector2> outer, List<Vector2> inner, Material material,
            Func<Vector2, float> resolveHeight, ProceduralLayerMeshAccumulator accumulator, in BandBuildParams band,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings, ProceduralSiteKey siteKey,
            RoadJunctionPlan junctionPlan, bool closed)
        {
            var fills = junctionPlan?.ObliqueFills;
            if (!ObliqueJunctionBandClipper.TryClip(outer, inner, closed, fills, out var runs))
                return FlushRun(parent, blockId, BuildRingRun(outer), BuildRingRun(inner), material,
                    resolveHeight, accumulator, in band, crossings, siteKey);

            var count = 0;
            foreach (var (outerRun, innerRun) in runs)
                count += FlushRun(parent, blockId, outerRun, innerRun, material,
                    resolveHeight, accumulator, in band, crossings, siteKey);
            return count;
        }

        private static int FlushRun(
            Transform parent,
            int blockId,
            List<Vector2> outerRun,
            List<Vector2> innerRun,
            Material material,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator,
            in BandBuildParams band,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            ProceduralSiteKey siteKey)
        {
            if (outerRun.Count < 2 || innerRun.Count < 2)
                return 0;

            DedupeConsecutive(outerRun);
            DedupeConsecutive(innerRun);
            if (outerRun.Count < 2 || innerRun.Count < 2)
                return 0;

            var mesh = RoadMeshBuilder.BuildBeveledBandMeshBetweenPolylines(
                outerRun, innerRun, resolveHeight, band.UvTile, band.BevelWidth, band.Lift,
                band.OuterEdgeDrop, band.BaseDepth,
                crossings: crossings,
                sampleLiftMeters: band.SampleLiftMeters,
                crossingTopOffsetMeters: band.CrossingTopOffset,
                crossingLengthMultiplier: band.CrossingLengthMultiplier);
            if (mesh == null)
                return 0;

            return ProceduralMeshEmitUtility.Emit(
                parent,
                ProceduralRoadNetworkNames.Sidewalks,
                $"Sidewalk_Block_{blockId}",
                mesh,
                material,
                accumulator,
                siteKey)
                ? 1
                : 0;
        }

        /// <summary>
        ///     The band's two rings for one block: the road-facing edge and the lot-facing edge.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         THE BLOCK'S OWN OUTLINE IS ALREADY CORRECT, and this is the fact that took far too long to
        ///         establish. <c>CityMathBlockLayoutGenerator</c> builds it with a fillet radius of
        ///         <c>R - districtInset</c> centred on the ROAD's arc centre, so its corner arcs are
        ///         concentric with the road's and its straight edges already run parallel to the road. The
        ///         band is therefore simply that outline, offset OUTWARD by the band width: an outward offset
        ///         is a parallel curve, so the corner arcs become concentric arcs of radius
        ///         <c>R - districtInset + bandWidth = R - roadHalf</c>, which is exactly the road edge, and
        ///         the straight edges stay parallel.
        ///     </para>
        ///     <para>
        ///         WHAT WAS WRONG BEFORE. The outline was rebuilt from <c>ExpandRect(boundsXZ, districtInset)
        ///         </c>, which grows the block rect out to the city RING corner - <c>2 * districtInset</c>
        ///         past the block edge rather than the band width. Everything downstream inherited that
        ///         2.4 m error and more: measured against the hand-drawn reference spline at the top-right
        ///         corner, the band massed at radius 33-36 m from the road's arc centre when it should be at
        ///         20.6-23 m.
        ///     </para>
        ///     <para>
        ///         Verified against that spline: it is an arc of radius 22.94 m about (187.46, 187.86), and
        ///         the road edge is <c>R - roadHalf = 23.0 m</c> about the same centre, so the human-drawn
        ///         curve IS the road edge and the outer ring belongs on it.
        ///     </para>
        /// </remarks>
        private static bool TryBuildBandRings(
            CityNamedArea block,
            float bandWidth,
            out List<Vector2> outerRing,
            out List<Vector2> innerRing)
        {
            outerRing = null;
            innerRing = null;

            var baseOutline = (block.HasRoundedOutline || block.ExteriorStreetEdges != null) &&
                              block.outlineXZ != null && block.outlineXZ.Length >= 3
                ? new List<Vector2>(block.outlineXZ)
                : CityNamedAreaOutlineBuilder.BuildMeshOutline(
                    block.boundsXZ, CityBlockCornerMask.None, 0f, 0f);
            if (baseOutline.Count < 3)
                return false;

            innerRing = baseOutline;
            outerRing = CityNamedAreaOutlineBuilder.OffsetOutlineUniform(baseOutline, bandWidth);
            return outerRing.Count >= 3 && innerRing.Count >= 3;
        }

        /// <summary>
        ///     Walks a closed ring into a run, repeating each vertex so the ring is described once per edge.
        ///     Self-contained: it never indexes a second polyline, because the two rings need not have the
        ///     same number of points.
        /// </summary>
        private static List<Vector2> BuildRingRun(IReadOnlyList<Vector2> ring)
        {
            var run = new List<Vector2>(ring.Count * 2 + 1);
            for (var i = 0; i < ring.Count; i++)
            {
                AppendRingPoint(run, ring[i]);
                AppendRingPoint(run, ring[(i + 1) % ring.Count]);
            }

            AppendRingPoint(run, ring[0]);
            return run;
        }

        private static void AppendRingPoint(List<Vector2> run, Vector2 point)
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

        public static Material ResolveSidewalkMaterial(RoadNetworkSettings settings)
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
