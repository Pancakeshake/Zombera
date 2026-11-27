using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Segment collection and spatial indexing for <see cref="InlandWaterHeightmapOverlay" />.</summary>
    /// <remarks>
    ///     Split out of the main file to keep both inside the project's 500-line limit, and because this is the half
    ///     of the overlay about WHERE the river is rather than what the cross-section does there. It owns two indexes
    ///     at different granularities deliberately: one answers "can this terrain tile be affected at all", once per
    ///     tile, and the other supplies the candidate list for one heightmap sample. The bake asks the first 144
    ///     times and the second 1.58 million times, so they are different questions and cannot share a resolution.
    /// </remarks>
    public sealed partial class InlandWaterHeightmapOverlay
    {
        /// <summary>One consecutive pair of river controls, with the profile needed to evaluate between them.</summary>
        private sealed class Segment
        {
            public InlandWaterFootprintPlan.Point A;
            public InlandWaterFootprintPlan.Point B;

            /// <summary>
            ///     Upper bound on this pair's own <see cref="RiverCrossSection.BankRadius" /> anywhere along it - the
            ///     larger of its two endpoints' bank radii.
            /// </summary>
            /// <remarks>
            ///     WHY A BOUND IS ENOUGH TO REJECT ON. A sample farther out than the station's bank radius touches no
            ///     band at all: <c>IsWet</c> is <c>distance &lt;= ShorelineRadius</c>, the shoreline is never wider
            ///     than the concealed edge, and the concealed edge is never wider than the bank. So
            ///     <c>BankRadius(t) = max(lerp(bankAtA, bankAtB, t), concealed(t))</c> can exceed neither the larger
            ///     endpoint's bank radius (a lerp never exceeds its larger end) nor its concealed radius (already
            ///     covered by that endpoint's bank). The bound therefore never rejects a segment that could have
            ///     contributed, and both the indexing below and the per-sample reject use THIS bound rather than the
            ///     endpoints' <c>ResolveBankRadius</c>, which is narrower whenever a control's target wet width
            ///     outruns its shoreline.
            /// </remarks>
            public float MaxBankRadius;
        }

        /// <summary>Cell size of the per-sample segment lookup grid, in metres.</summary>
        /// <remarks>
        ///     A TERRAIN TILE IS TOO COARSE TO LOOK A SAMPLE UP IN. Tiles are 1000 m across, so bucketing only by
        ///     tile hands every sample the whole river reach inside its tile - measured at ~202 candidate segments
        ///     per sample, of which fewer than one in a hundred was ever within reach. An index has to be finer than
        ///     the reach it screens, and the reach is at most ~55 m, so 64 m cells cut the candidate list roughly
        ///     threefold for no storage worth mentioning.
        ///     <para>
        ///     THE REACH ALSO SETS HOW MUCH FINER IS WORTH IT. Stations sit ~2.8 m apart along the spine, so any cell
        ///     size still holds every station within one reach either side of it - about forty - and that floor, not
        ///     the cell size, is what a per-sample candidate list costs from here on.
        ///     </para>
        /// </remarks>
        private const float SegmentLookupCellSizeMeters = 64f;

        /// <summary>Relative slack applied to a segment's reach before it is squared for the per-sample reject.</summary>
        /// <remarks>
        ///     The reject compares SQUARED distances and squaring is not exactly monotone in floating point, so the
        ///     bound is widened by a tenth of a percent - centimetres on a fifty-metre reach. Correctness does not
        ///     rest on the slack: the reject is only ever allowed to SKIP work, and every candidate that survives is
        ///     still put through the exact band checks. The slack guarantees no candidate is skipped that those checks
        ///     would have kept.
        /// </remarks>
        private const float ReachSlack = 1.001f;

        private readonly List<Segment> _segments;

        /// <summary>Segments bucketed by terrain tile: "can this tile be affected at all".</summary>
        private readonly Dictionary<WorldTileCoord, List<int>> _segmentsByTile;

        /// <summary>Segments bucketed by <see cref="SegmentLookupCellSizeMeters"/>: "which candidates for this sample".</summary>
        private readonly Dictionary<WorldTileCoord, List<int>> _segmentsByCell;

        /// <summary>The segment geometry flattened into parallel arrays, for the per-sample reach reject.</summary>
        /// <remarks>
        ///     ONE ARRAY PER INPUT, BECAUSE THE REJECT RUNS 300 MILLION TIMES A BAKE. Deciding it needs the pair's
        ///     endpoints, its direction, its squared length and its reach; reading those off a <see cref="Segment" />
        ///     through two <c>Vector2</c> properties and a <c>Vector2.Distance</c> call cost ~93 ns per candidate -
        ///     30 s of a 34 s bake once the cross-section builds had been taken out of it. The same numbers in flat
        ///     arrays, with the arithmetic written out, is the same answer with no indirection.
        /// </remarks>
        private float[] _segmentAX = System.Array.Empty<float>();
        private float[] _segmentAZ = System.Array.Empty<float>();
        private float[] _segmentAbX = System.Array.Empty<float>();
        private float[] _segmentAbZ = System.Array.Empty<float>();
        private float[] _segmentLengthSq = System.Array.Empty<float>();
        private float[] _segmentMaxBankSq = System.Array.Empty<float>();

        /// <summary>Cached last lookup, so a row-major bake pays one dictionary probe per cell, not per sample.</summary>
        private WorldTileCoord _lastCell;
        private List<int> _lastCellSegments;
        private bool _hasLastCell;

        public int SegmentCount => _segments.Count;

        /// <summary>Number of terrain tiles holding at least one segment.</summary>
        public int TileCount => _segmentsByTile.Count;

        /// <summary>
        ///     True when an ocean segment is genuinely out at sea, rather than the coastal step the overlay still needs.
        /// </summary>
        /// <remarks>
        ///     A segment is treated as open sea only when BOTH endpoints are already at or below sea level AND their
        ///     levels agree to within a metre. The second test is what keeps the useful case: a segment whose endpoints
        ///     are pinned to sea level and whose upstream neighbour is far above it is exactly where the surface has a
        ///     step, and it is the segment the carve resolves. Skipping it left the overlay to answer with its
        ///     predecessor's level.
        /// </remarks>
        private static bool IsDeepOceanSegment(
            InlandWaterFootprintPlan.Point a, InlandWaterFootprintPlan.Point b) =>
            a.SurfaceWorldY <= 0f && b.SurfaceWorldY <= 0f &&
            Mathf.Abs(a.SurfaceWorldY - b.SurfaceWorldY) <= 1f;

        /// <summary>
        ///     Builds an overlay for every river run in <paramref name="footprint" />, or null when there is no river
        ///     to overlay.
        /// </summary>
        public static InlandWaterHeightmapOverlay Build(
            LandformField field,
            float[] preCarveHeights,
            InlandWaterFootprintPlan footprint,
            HydrologyProfile profile,
            HydrologyPlan plan,
            bool[] exclusionMask,
            float tileSizeMeters,
            Vector2 worldOriginXZ,
            float evaluationCellSizeMeters) => Build(field, preCarveHeights, footprint, profile, plan,
                exclusionMask, tileSizeMeters, worldOriginXZ, evaluationCellSizeMeters, null);

        public static InlandWaterHeightmapOverlay Build(
            LandformField field, float[] preCarveHeights, InlandWaterFootprintPlan footprint,
            HydrologyProfile profile, HydrologyPlan plan, bool[] exclusionMask, float tileSizeMeters,
            Vector2 worldOriginXZ, float evaluationCellSizeMeters, WaterRibbonValidationSettings? ribbon)
        {
            if (field == null || preCarveHeights == null || footprint == null || profile == null)
                return null;
            if (preCarveHeights.Length != field.Width * field.Height)
                return null;

            var overlay = new InlandWaterHeightmapOverlay(
                preCarveHeights,
                field,
                profile,
                plan,
                exclusionMask,
                profile.SeaLevelWorldY,
                profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters,
                tileSizeMeters,
                worldOriginXZ,
                evaluationCellSizeMeters);
            overlay.CollectSegments(footprint, ribbon);
            overlay.PrepareSegmentGeometry();
            overlay.IndexSegments();
            overlay._carvePlan = footprint;
            overlay._carvedFieldWidth = field.Width;
            overlay._carvedFieldHeight = field.Height;
            return overlay.SegmentCount == 0 ? null : overlay;
        }

        /// <summary>
        ///     Pads, lakes and exclusions are never overlaid: the carve yields to them, so a heightmap pass that did
        ///     not would re-dig a pad plateau or a lake bed the rest of the pipeline believes is settled.
        /// </summary>
        private static bool[] BuildExclusionMask(
            LandformField field, HydrologyPlan plan, bool[] exclusionMask)
        {
            var count = field.Width * field.Height;
            var excluded = new bool[count];
            for (var i = 0; i < count; i++)
            {
                if (exclusionMask != null && i < exclusionMask.Length && exclusionMask[i])
                {
                    excluded[i] = true;
                    continue;
                }

                if (plan?.WaterClass == null || i >= plan.WaterClass.Length)
                    continue;
                var waterClass = plan.WaterClass[i];
                if (waterClass == WorldWaterClass.Ocean || waterClass == WorldWaterClass.Lake)
                    excluded[i] = true;
            }

            return excluded;
        }

        private void CollectSegments(InlandWaterFootprintPlan footprint, WaterRibbonValidationSettings? ribbon)
        {
            var sampler = ribbon.HasValue ? new WaterRibbonSampler() : null;
            foreach (var feature in footprint.Features)
            {
                if (feature?.IsRiver != true || feature.Points.Count < 2)
                    continue;

                if (ribbon.HasValue && InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, ribbon.Value, sampler))
                    CollectSampledSegments(feature.Points, sampler);
                else
                    CollectOriginalSegments(feature.Points);
            }
        }

        private void CollectOriginalSegments(IReadOnlyList<InlandWaterFootprintPlan.Point> controls)
        {
            for (var i = 1; i < controls.Count; i++)
                AddSegment(controls[i - 1], controls[i]);
        }

        private void CollectSampledSegments(IReadOnlyList<InlandWaterFootprintPlan.Point> controls, WaterRibbonSampler sampler)
        {
            // One sample makes no segment, and its 0/0 parameter is NaN: Mono casts it to int.MinValue (crash), .NET 10 to 0.
            if (sampler.Count < 2)
                return;
            var samples = new InlandWaterFootprintPlan.Point[sampler.Count];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = CopyRibbonStation(controls, sampler, i);

            // Merge up to four adjacent spans when the terrain heightmap cannot resolve the deviation.
            // Keep the short curve segments at steep grades and tight bends.
            var a = 0;
            while (a < samples.Length - 1)
            {
                var b = a + 1;
                while (b + 1 < samples.Length && b - a < 4 && CanMergeStations(samples, a, b + 1))
                    b++;

                AddSegment(samples[a], samples[b]);
                a = b;
            }
        }

        private static InlandWaterFootprintPlan.Point CopyRibbonStation(
            IReadOnlyList<InlandWaterFootprintPlan.Point> controls, WaterRibbonSampler sampler, int index)
        {
            var parameter = index / (float)(sampler.Count - 1) * (controls.Count - 1);
            var from = Mathf.Min(Mathf.FloorToInt(parameter), controls.Count - 2);
            var fraction = parameter - from;
            var a = controls[from];
            var b = controls[from + 1];
            var station = (fraction < 0.5f ? a : b).Clone();
            var center = sampler.Center(index);
            station.CenterXZ = new Vector2(center.x, center.z);
            station.SurfaceWorldY = center.y;
            station.TargetWetHalfWidthMeters = Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, fraction);
            station.BedHalfWidthMeters = Mathf.Lerp(a.BedHalfWidthMeters, b.BedHalfWidthMeters, fraction);
            station.RequestedBedClearanceMeters = Mathf.Lerp(a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, fraction);
            return station;
        }

        private static bool CanMergeStations(InlandWaterFootprintPlan.Point[] samples, int first, int last)
        {
            var a = samples[first];
            var b = samples[last];
            for (var i = first + 1; i < last; i++)
            {
                var station = samples[i];
                if (a.InOceanOverlap != station.InOceanOverlap || b.InOceanOverlap != station.InOceanOverlap ||
                    a.InLakeOverlap != station.InLakeOverlap || b.InLakeOverlap != station.InLakeOverlap ||
                    a.CarveSkipped != station.CarveSkipped || b.CarveSkipped != station.CarveSkipped)
                    return false;

                if (!CanApproximateStation(a, b, station))
                    return false;
            }
            return true;
        }

        private static bool HasMatchingOwnership(InlandWaterFootprintPlan.Point a, InlandWaterFootprintPlan.Point b) =>
            a.InOceanOverlap == b.InOceanOverlap && a.InLakeOverlap == b.InLakeOverlap &&
            a.CarveSkipped == b.CarveSkipped;

        private static bool CanApproximateStation(InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b, InlandWaterFootprintPlan.Point station)
        {
            const float shapeTolerance = 0.1f;
            var t = InlandWaterFootprintPlan.ProjectOnto(a, b, station.CenterXZ);
            var position = Vector2.Lerp(a.CenterXZ, b.CenterXZ, t);
            return (station.CenterXZ - position).sqrMagnitude <= 0.0625f &&
                   Mathf.Abs(station.SurfaceWorldY - Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t)) <= shapeTolerance &&
                   Mathf.Abs(station.TargetWetHalfWidthMeters - Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t)) <= shapeTolerance &&
                   Mathf.Abs(station.BedHalfWidthMeters - Mathf.Lerp(a.BedHalfWidthMeters, b.BedHalfWidthMeters, t)) <= shapeTolerance &&
                   Mathf.Abs(station.RequestedBedClearanceMeters - Mathf.Lerp(a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t)) <= shapeTolerance;
        }

        private void AddSegment(InlandWaterFootprintPlan.Point a, InlandWaterFootprintPlan.Point b)
        {
            if (a.InOceanOverlap && b.InOceanOverlap && IsDeepOceanSegment(a, b))
                return;

            var channelReach = Mathf.Max(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters) +
                               InlandWaterFootprintPlan.RiverLipWidthMeters;
            var bankReach = Mathf.Max(
                RiverCrossSection.At(a, _profile, _evaluationCellSize, true).BankRadius,
                RiverCrossSection.At(b, _profile, _evaluationCellSize, true).BankRadius);
            _segments.Add(new Segment { A = a, B = b, MaxBankRadius = Mathf.Max(channelReach, bankReach) });
        }

        /// <summary>
        ///     The pre-carve ground at a heightmap sample, interpolated the same way
        ///     <c>LandformFieldSampling.SampleBilinear</c> interpolates the live field.
        /// </summary>
        /// <remarks>
        ///     BILINEAR, AND THAT IS THE POINT. Reading the containing planning cell's value instead made the
        ///     bank blend into a 15 m STAIRCASE: the outer leg is <c>Lerp(baseline, crest, fall)</c>, so a
        ///     baseline that jumps by the full cell-to-cell height difference at every cell boundary drew the
        ///     same jump into the finished terrain - the faceted ribs that run along a carved river. The live
        ///     field is resampled bilinearly everywhere else in the pipeline, so a baseline read any other way
        ///     is also a second definition of the same ground.
        /// </remarks>
        private float SamplePreCarveBilinear(float worldX, float worldZ)
        {
            if (_preCarveHeights == null || _preCarveHeights.Length == 0)
                return 0f;

            var invCell = 1f / _fieldCellSize;
            var fx = (worldX - _originXZ.x) * invCell - 0.5f;
            var fz = (worldZ - _originXZ.y) * invCell - 0.5f;
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            var tx = fx - x0;
            var tz = fz - z0;

            var hx0 = Mathf.Lerp(SamplePreCarveClamped(x0, z0), SamplePreCarveClamped(x0 + 1, z0), tx);
            var hx1 = Mathf.Lerp(SamplePreCarveClamped(x0, z0 + 1), SamplePreCarveClamped(x0 + 1, z0 + 1), tx);
            return Mathf.Lerp(hx0, hx1, tz);
        }

        private float SamplePreCarveClamped(int x, int z)
        {
            x = Mathf.Clamp(x, 0, _fieldWidth - 1);
            z = Mathf.Clamp(z, 0, _fieldHeight - 1);
            return _preCarveHeights[z * _fieldWidth + x];
        }

        /// <summary>Flattens every segment's endpoints, direction, squared length and reach into parallel arrays.</summary>
        /// <remarks>
        ///     The values are copied verbatim from the <see cref="Segment" /> list, which the survivors still read, so
        ///     the geometry keeps a single source of truth.
        /// </remarks>
        private void PrepareSegmentGeometry()
        {
            var count = _segments.Count;
            _segmentAX = new float[count];
            _segmentAZ = new float[count];
            _segmentAbX = new float[count];
            _segmentAbZ = new float[count];
            _segmentLengthSq = new float[count];
            _segmentMaxBankSq = new float[count];

            for (var i = 0; i < count; i++)
            {
                var segment = _segments[i];
                var a = segment.A.CenterXZ;
                var b = segment.B.CenterXZ;
                var abX = b.x - a.x;
                var abZ = b.y - a.y;
                var reach = segment.MaxBankRadius * ReachSlack;
                _segmentAX[i] = a.x;
                _segmentAZ[i] = a.y;
                _segmentAbX[i] = abX;
                _segmentAbZ[i] = abZ;
                _segmentLengthSq[i] = abX * abX + abZ * abZ;
                _segmentMaxBankSq[i] = reach * reach;
            }
        }

        /// <summary>
        ///     Buckets every segment into both indexes, by the box its own reach covers rather than by its spine.
        /// </summary>
        private void IndexSegments()
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                var segment = _segments[i];
                var reach = segment.MaxBankRadius;
                var min = Vector2.Min(segment.A.CenterXZ, segment.B.CenterXZ) - Vector2.one * reach;
                var max = Vector2.Max(segment.A.CenterXZ, segment.B.CenterXZ) + Vector2.one * reach;
                AddToIndex(_segmentsByTile, min, max, _tileSizeMeters, i);
                AddToIndex(_segmentsByCell, min, max, SegmentLookupCellSizeMeters, i);
            }
        }

        /// <remarks>
        ///     Divides rather than multiplying by a stored reciprocal: the bucket bounds decide whether a segment is
        ///     in a sample's candidate list at all, and an index that lands one cell off would leave a reaching
        ///     segment out of the list entirely rather than merely later in it.
        /// </remarks>
        private void AddToIndex(
            Dictionary<WorldTileCoord, List<int>> index,
            Vector2 minXZ,
            Vector2 maxXZ,
            float cellSize,
            int segmentIndex)
        {
            var minX = Mathf.FloorToInt((minXZ.x - _worldOriginXZ.x) / cellSize);
            var maxX = Mathf.FloorToInt((maxXZ.x - _worldOriginXZ.x) / cellSize);
            var minZ = Mathf.FloorToInt((minXZ.y - _worldOriginXZ.y) / cellSize);
            var maxZ = Mathf.FloorToInt((maxXZ.y - _worldOriginXZ.y) / cellSize);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var key = new WorldTileCoord(x, z);
                    if (!index.TryGetValue(key, out var list))
                    {
                        list = new List<int>(4);
                        index[key] = list;
                    }

                    list.Add(segmentIndex);
                }
            }
        }

        /// <summary>
        ///     The candidate segments for one heightmap sample, or null when the sample is in no cell that any
        ///     segment's reach covers.
        /// </summary>
        /// <remarks>
        ///     A NARROW-PHASE CANDIDATE LIST, NOT A VERDICT. Everything it returns still has to survive the reach
        ///     reject and then the exact band checks; this only decides which segments are worth asking about.
        /// </remarks>
        private List<int> ResolveCellSegments(float worldX, float worldZ)
        {
            var cell = new WorldTileCoord(
                Mathf.FloorToInt((worldX - _worldOriginXZ.x) / SegmentLookupCellSizeMeters),
                Mathf.FloorToInt((worldZ - _worldOriginXZ.y) / SegmentLookupCellSizeMeters));
            if (_hasLastCell && cell.Equals(_lastCell))
                return _lastCellSegments;

            _lastCell = cell;
            _hasLastCell = true;
            _lastCellSegments = _segmentsByCell.TryGetValue(cell, out var list) ? list : null;
            return _lastCellSegments;
        }

        /// <summary>
        ///     True when this world XZ lies in a terrain tile that actually holds segments, and can therefore be
        ///     affected.
        /// </summary>
        /// <remarks>
        ///     Lets a bake skip the overlay wholesale for tiles its geometry never reaches. The overlay only reshapes
        ///     ground within a few tens of metres of a river, so on a whole-map bake the overwhelming majority of tiles
        ///     are untouched - and asking each of their 263,169 heightmap samples to discover that individually is most
        ///     of the cost of the pass. One tile-granularity test replaces all of them.
        /// </remarks>
        public bool MayAffect(float worldX, float worldZ)
        {
            var tile = new WorldTileCoord(
                Mathf.FloorToInt((worldX - _worldOriginXZ.x) / _tileSizeMeters),
                Mathf.FloorToInt((worldZ - _worldOriginXZ.y) / _tileSizeMeters));
            return _segmentsByTile.ContainsKey(tile);
        }
    }
}
