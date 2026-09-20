using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Applies the river cross-section at TERRAIN heightmap resolution, replacing the coarse 15 m planning-grid
    ///     contribution inside the river envelope.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. The carve runs on the planning grid, whose cells are about fifteen metres across, and
    ///     the heightmap baker then resamples that grid bilinearly into a raster whose samples are under two metres
    ///     apart. A 39 m opening cannot be represented in the field at all, so the baked terrain inherited a
    ///     smeared trench: the waterline landed wherever the bilinear kernel put it, not where the cross-section
    ///     says. This overlay evaluates the SAME pure cross-section at every heightmap sample, so the excavated
    ///     shape is the one the carve intended rather than the one the raster could carry.
    ///     </para>
    ///     <para>
    ///     IT REPLACES, RATHER THAN LOWERING AGAIN. Inside the envelope the sample is recomputed from the PRE-CARVE
    ///     ground and the cross-section; adding a second lowering pass on top of the coarse result would compound
    ///     two approximations of the same ditch. The pre-carve heights are captured before
    ///     <c>CarveWaterFeaturesStage</c> mutates the field, which is the only moment that baseline exists.
    ///     </para>
    ///     <para>
    ///     ORDER IS LOAD-BEARING: every bed dig is resolved before any bank raise, and a sample that ended below
    ///     any touching reach's surface is WET, so nothing may raise it. Raising first would let a bank fill a bed
    ///     the dig had just cut - the failure the coarse carver's pass-wide bed veto was written for.
    ///     </para>
    /// </remarks>
    public sealed class InlandWaterHeightmapOverlay
    {
        /// <summary>One consecutive pair of river controls, with the profile needed to evaluate between them.</summary>
        private sealed class Segment
        {
            public InlandWaterFootprintPlan.Point A;
            public InlandWaterFootprintPlan.Point B;
        }

        private readonly float[] _preCarveHeights;
        private readonly int _fieldWidth;
        private readonly int _fieldHeight;
        private readonly float _fieldCellSize;

        /// <summary>
        ///     Cell size the cross-section is EVALUATED at, in metres - the heightmap sample spacing, not the
        ///     planning cell size.
        /// </summary>
        /// <remarks>
        ///     THE WHOLE POINT OF THIS TYPE. The evaluator floors the bed radius to one cell so the COARSE raster
        ///     reaches a cell centre and actually excavates; at 15 m that floor is wider than the design's own deep
        ///     bed, so the coarse field cannot express a 39 m opening with a 55% bed at all. Evaluated at the ~1.95 m
        ///     heightmap spacing the same cross-section floors at 1.95 m and produces the authored shape exactly -
        ///     which is what makes the baked terrain carry the real channel instead of the planner's approximation.
        /// </remarks>
        private readonly float _evaluationCellSize;
        private readonly Vector2 _originXZ;
        private readonly float _tileSizeMeters;
        private readonly Vector2 _worldOriginXZ;
        private readonly float _seaLevelWorldY;
        private readonly float _ceilingWorldY;
        private readonly bool[] _excludedCells;
        private readonly HydrologyProfile _profile;
        private readonly List<Segment> _segments;
        private readonly Dictionary<WorldTileCoord, List<int>> _segmentsByTile;

        /// <summary>Cached last tile lookup, so a row-major bake pays one dictionary probe per tile, not per sample.</summary>
        private WorldTileCoord _lastTile;
        private List<int> _lastTileSegments;
        private bool _hasLastTile;

        public int SegmentCount => _segments.Count;
        public int TileCount => _segmentsByTile.Count;

        private InlandWaterHeightmapOverlay(
            float[] preCarveHeights,
            LandformField field,
            HydrologyProfile profile,
            HydrologyPlan plan,
            bool[] exclusionMask,
            float seaLevelWorldY,
            float ceilingWorldY,
            float tileSizeMeters,
            Vector2 worldOriginXZ,
            float evaluationCellSizeMeters)
        {
            _preCarveHeights = preCarveHeights;
            _fieldWidth = field.Width;
            _fieldHeight = field.Height;
            _fieldCellSize = field.CellSize;
            _evaluationCellSize = Mathf.Max(0.01f, evaluationCellSizeMeters);
            _originXZ = field.OriginXZ;
            _profile = profile;
            _seaLevelWorldY = seaLevelWorldY;
            _ceilingWorldY = ceilingWorldY;
            _tileSizeMeters = Mathf.Max(1f, tileSizeMeters);
            _worldOriginXZ = worldOriginXZ;
            _excludedCells = BuildExclusionMask(field, plan, exclusionMask);
            _segments = new List<Segment>();
            _segmentsByTile = new Dictionary<WorldTileCoord, List<int>>();
        }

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
            float evaluationCellSizeMeters)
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
            overlay.CollectSegments(footprint);
            overlay.IndexSegmentsByTile();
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

        private void CollectSegments(InlandWaterFootprintPlan footprint)
        {
            var features = footprint.Features;
            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;
                for (var i = 1; i < feature.Points.Count; i++)
                {
                    var a = feature.Points[i - 1];
                    var b = feature.Points[i];
                    if (a.InOceanOverlap && b.InOceanOverlap)
                        continue;
                    _segments.Add(new Segment { A = a, B = b });
                }
            }
        }

        /// <summary>
        ///     Buckets each segment into every terrain tile its influence can reach, so a bake only tests the
        ///     segments near it rather than the whole river network.
        /// </summary>
        private void IndexSegmentsByTile()
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                var segment = _segments[i];
                var reach = Mathf.Max(
                    InlandWaterFootprintPlan.ResolveBankRadius(segment.A, _profile),
                    InlandWaterFootprintPlan.ResolveBankRadius(segment.B, _profile));
                var min = Vector2.Min(segment.A.CenterXZ, segment.B.CenterXZ) - Vector2.one * reach;
                var max = Vector2.Max(segment.A.CenterXZ, segment.B.CenterXZ) + Vector2.one * reach;
                ForEachTile(min, max, tile => AddToTile(tile, i));
            }
        }

        private void AddToTile(WorldTileCoord tile, int segmentIndex)
        {
            if (!_segmentsByTile.TryGetValue(tile, out var list))
            {
                list = new List<int>(4);
                _segmentsByTile[tile] = list;
            }

            list.Add(segmentIndex);
        }

        private void ForEachTile(Vector2 minXZ, Vector2 maxXZ, System.Action<WorldTileCoord> visit)
        {
            var minX = Mathf.FloorToInt((minXZ.x - _worldOriginXZ.x) / _tileSizeMeters);
            var maxX = Mathf.FloorToInt((maxXZ.x - _worldOriginXZ.x) / _tileSizeMeters);
            var minZ = Mathf.FloorToInt((minXZ.y - _worldOriginXZ.y) / _tileSizeMeters);
            var maxZ = Mathf.FloorToInt((maxXZ.y - _worldOriginXZ.y) / _tileSizeMeters);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                    visit(new WorldTileCoord(x, z));
            }
        }

        /// <summary>
        ///     Resolves the terrain height at one heightmap sample. Returns <paramref name="fieldWorldY" /> unchanged
        ///     when the sample is outside every river envelope or is owned by something the carve yields to.
        /// </summary>
        public float Resolve(float worldX, float worldZ, float fieldWorldY) =>
            Resolve(worldX, worldZ, fieldWorldY, out _);

        /// <summary>
        ///     As <see cref="Resolve(float, float, float)" />, and reports whether ANY segment's envelope reached this
        ///     sample.
        /// </summary>
        /// <remarks>
        ///     <paramref name="inEnvelope" /> is what makes "the overlay leaves terrain beyond its envelope alone"
        ///     a checkable claim. Distance to the segment that happens to be nearest the point being measured says
        ///     nothing: a river's course is dense, and a NEIGHBOURING station's 39 m trench legitimately reaches
        ///     points that are far outside the station the caller was looking at. Without this, a probe reads that
        ///     as the overlay cutting where it should not.
        /// </remarks>
        public float Resolve(float worldX, float worldZ, float fieldWorldY, out bool inEnvelope)
        {
            inEnvelope = false;
            var cellX = Mathf.FloorToInt((worldX - _originXZ.x) / _fieldCellSize);
            var cellZ = Mathf.FloorToInt((worldZ - _originXZ.y) / _fieldCellSize);
            if (cellX < 0 || cellZ < 0 || cellX >= _fieldWidth || cellZ >= _fieldHeight)
                return fieldWorldY;

            var fieldIndex = cellZ * _fieldWidth + cellX;
            if (_excludedCells[fieldIndex])
                return fieldWorldY;

            var baseline = _preCarveHeights[fieldIndex];
            if (baseline > _ceilingWorldY)
                return fieldWorldY;

            var indices = ResolveTileSegments(worldX, worldZ);
            if (indices == null || indices.Count == 0)
                return fieldWorldY;

            var position = new Vector2(worldX, worldZ);
            return ResolveEnvelope(indices, position, baseline, fieldWorldY, ref inEnvelope);
        }

        private List<int> ResolveTileSegments(float worldX, float worldZ)
        {
            var tile = new WorldTileCoord(
                Mathf.FloorToInt((worldX - _worldOriginXZ.x) / _tileSizeMeters),
                Mathf.FloorToInt((worldZ - _worldOriginXZ.y) / _tileSizeMeters));
            if (_hasLastTile && tile.Equals(_lastTile))
                return _lastTileSegments;

            _lastTile = tile;
            _hasLastTile = true;
            _lastTileSegments = _segmentsByTile.TryGetValue(tile, out var list) ? list : null;
            return _lastTileSegments;
        }

        /// <summary>
        ///     True when this world XZ lies in a tile that actually holds segments, and can therefore be affected.
        /// </summary>
        /// <remarks>
        ///     Lets a bake skip the overlay wholesale for tiles its geometry never reaches. The overlay only reshapes
        ///     ground within a few tens of metres of a river, so on a whole-map bake the overwhelming majority of tiles are
        ///     untouched - and asking each of their 263,169 heightmap samples to discover that individually is most of the
        ///     cost of the pass. One tile-granularity test replaces all of them.
        /// </remarks>
        public bool MayAffect(float worldX, float worldZ)
        {
            var tile = new WorldTileCoord(
                Mathf.FloorToInt((worldX - _worldOriginXZ.x) / _tileSizeMeters),
                Mathf.FloorToInt((worldZ - _worldOriginXZ.y) / _tileSizeMeters));
            return _segmentsByTile.ContainsKey(tile);
        }

        /// <remarks>
        ///     The per-segment cross-section is resolved ONCE per segment per sample and reused by both passes. The
        ///     earlier shape called <see cref="TrySample"/> in each pass, which doubled the segment tests for every sample
        ///     - measured at 637 million tests across a 144-tile bake, with each test building a cross-section struct. The
        ///     buffer is a field rather than a local so the per-sample work allocates nothing.
        /// </remarks>
        /// <summary>
        ///     The two ordered passes: resolve every dig, then raise only where the sample did not end up wet.
        /// </summary>
        private float ResolveEnvelope(
            List<int> indices, Vector2 position, float baseline, float fieldWorldY, ref bool inEnvelope)
        {
            var height = fieldWorldY;
            var wetBelow = float.NegativeInfinity;
            var count = 0;
            EnsureSampleBuffer(indices.Count);

            for (var k = 0; k < indices.Count; k++)
            {
                if (!TrySample(indices[k], position, out var section, out var distance))
                    continue;
                _sampleSections[count] = section;
                _sampleDistances[count] = distance;
                count++;

                if (distance <= section.BankRadius)
                    inEnvelope = true;
                if (section.IsWet(distance))
                    wetBelow = Mathf.Max(wetBelow, section.SurfaceWorldY);
            }

            // The coarse carve already lowered this ground under a reach's surface, so it IS wet bed even if the
            // fine envelope puts the sample just outside the opening at this station.
            var wet = fieldWorldY < wetBelow;

            for (var k = 0; k < count; k++)
            {
                // PAST BankRadius the cross-section contributes nothing: EvaluateBank returns Untouched and a zero
                // target, and the envelope has already recorded that this segment does not reach here. Skipping those
                // segments is the difference between a whole-map bake that only has to touch the ground near a river and
                // one that samples the entire terrain against every segment - measured at 637 million segment tests for a
                // 144-tile bake, of which the overwhelming majority were out of range.
                if (_sampleDistances[k] > _sampleSections[k].BankRadius)
                    continue;

                var section = _sampleSections[k];
                var target = section.Evaluate(_sampleDistances[k], baseline, out var band);
                if (band == RiverSectionBand.Bed || band == RiverSectionBand.Shore)
                {
                    height = Mathf.Min(height, target);
                }
                else if (band == RiverSectionBand.Bank && !wet)
                {
                    height = Mathf.Max(height, target);
                }
            }

            LastSegmentsTested += count;
            return height;
        }

        /// <summary>Per-sample scratch for the resolved cross-sections, grown on demand and never per sample.</summary>
        private RiverCrossSection[] _sampleSections = System.Array.Empty<RiverCrossSection>();

        /// <summary>Per-sample scratch for each resolved section's distance, parallel to <see cref="_sampleSections"/>.</summary>
        private float[] _sampleDistances = System.Array.Empty<float>();

        private void EnsureSampleBuffer(int capacity)
        {
            if (_sampleSections.Length >= capacity)
                return;

            // Grow with headroom so a sample with slightly more segments than the last does not reallocate every time.
            var size = Mathf.Max(capacity, 16);
            _sampleSections = new RiverCrossSection[size];
            _sampleDistances = new float[size];
        }

        /// <summary>Segment tests issued by the last bake. Diagnostics for the overlay's own cost.</summary>
        public static long LastSegmentsTested;

        /// <summary>Resets the overlay's own diagnostics, so a run reports its own numbers.</summary>
        public static void ResetDiagnostics() => LastSegmentsTested = 0;

        private bool TrySample(int segmentIndex, Vector2 position, out RiverCrossSection section, out float distance)
        {
            section = default;
            distance = 0f;
            var segment = _segments[segmentIndex];
            var ab = segment.B.CenterXZ - segment.A.CenterXZ;
            var lengthSq = ab.sqrMagnitude;
            float t;
            if (lengthSq <= 0.0001f)
            {
                t = 0f;
                distance = Vector2.Distance(position, segment.A.CenterXZ);
            }
            else
            {
                t = Mathf.Clamp01(Vector2.Dot(position - segment.A.CenterXZ, ab) / lengthSq);
                distance = Vector2.Distance(position, segment.A.CenterXZ + t * ab);
            }

            section = RiverCrossSection.Interpolate(segment.A, segment.B, t, _profile, _evaluationCellSize, true);
            return !section.IsDegenerate;
        }
    }
}
