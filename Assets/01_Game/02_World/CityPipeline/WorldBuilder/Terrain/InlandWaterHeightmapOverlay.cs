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
    ///     <para>
    ///     SEGMENT COLLECTION AND INDEXING LIVE IN <c>InlandWaterHeightmapOverlay.Segments.cs</c>, which also owns
    ///     the two spatial indexes and the flat geometry the per-sample reject reads.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterHeightmapOverlay
    {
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
            _segmentsByCell = new Dictionary<WorldTileCoord, List<int>>();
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
            overlay.PrepareSegmentGeometry();
            overlay.IndexSegments();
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

            var baseline = SamplePreCarveBilinear(worldX, worldZ);
            if (baseline > _ceilingWorldY)
                return fieldWorldY;

            var indices = ResolveCellSegments(worldX, worldZ);
            if (indices == null || indices.Count == 0)
                return fieldWorldY;

            var position = new Vector2(worldX, worldZ);
            return ResolveEnvelope(indices, position, baseline, fieldWorldY, ref inEnvelope);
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

        /// <summary>
        ///     The two ordered passes: resolve every dig, then place the bank of the NEAREST reaching segment.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WETNESS IS DECIDED AFTER THE DIG, from the dug height against the highest surface of any segment
        ///     whose opening reaches this sample. Deciding it from the incoming field value instead made the
        ///     answer depend on the order segments happened to be tested in: a bank resolved before the bed
        ///     that overlaps it could lift a sample the dig had already put under water.
        ///     </para>
        ///     <para>
        ///     THE BANK IS SIGNED AND COMES FROM ONE SEGMENT. <c>Mathf.Max</c> over every overlapping bank
        ///     could only ever raise, so ground standing above the shoulder kept its natural height and the
        ///     blend stopped dead against it - and taking the highest of several reaches put the sample on
        ///     whichever segment had the highest crest rather than the one it is actually beside. The nearest
        ///     segment's own target, applied in both directions, is continuous by construction and lands on the
        ///     pre-carve ground at <c>BankRadius</c>, so the envelope's own edge introduces no step.
        ///     </para>
        ///     <para>
        ///     The per-segment cross-section is resolved ONCE per segment per sample and reused by both passes,
        ///     and the resolved pairs live in fields rather than locals so the per-sample work allocates
        ///     nothing. An earlier shape rebuilt the cross-section in each pass - measured at 637 million tests
        ///     across a 144-tile bake, with a fresh section struct at every one.
        ///     </para>
        /// </remarks>
        private float ResolveEnvelope(
            List<int> indices, Vector2 position, float baseline, float fieldWorldY, ref bool inEnvelope)
        {
            var height = fieldWorldY;
            var wetSurface = float.NegativeInfinity;
            var count = 0;
            EnsureSampleBuffer(indices.Count);

            var px = position.x;
            var pz = position.y;
            var segmentAX = _segmentAX;
            var segmentAZ = _segmentAZ;
            var segmentAbX = _segmentAbX;
            var segmentAbZ = _segmentAbZ;
            var segmentLengthSq = _segmentLengthSq;
            var segmentMaxBankSq = _segmentMaxBankSq;
            var segments = _segments;

            // THE REACH TEST IS WRITTEN OUT HERE, NOT CALLED. It runs once per candidate per sample - hundreds of
            // millions of times for one 144-tile bake - and virtually every candidate is out of reach, so the cost of
            // this loop IS the cost of the reject. Every operand is a flat array element and every comparison is on
            // SQUARED distance, which is what took a candidate from ~93 ns to arithmetic. The bound is deliberately
            // slacker than the exact one, so the reject can only ever skip work the checks below would have discarded.
            for (var k = 0; k < indices.Count; k++)
            {
                var index = indices[k];
                var ax = segmentAX[index];
                var az = segmentAZ[index];
                var abX = segmentAbX[index];
                var abZ = segmentAbZ[index];
                var lengthSq = segmentLengthSq[index];
                var dx = px - ax;
                var dz = pz - az;
                float t;
                if (lengthSq <= 0.0001f)
                {
                    t = 0f;
                }
                else
                {
                    t = Mathf.Clamp01((dx * abX + dz * abZ) / lengthSq);
                }

                var ex = px - (ax + t * abX);
                var ez = pz - (az + t * abZ);
                var distanceSq = ex * ex + ez * ez;
                if (distanceSq > segmentMaxBankSq[index])
                {
                    LastSegmentsRejected++;
                    continue;
                }

                var distance = Mathf.Sqrt(distanceSq);
                var segment = segments[index];
                var section = RiverCrossSection.Interpolate(
                    segment.A, segment.B, t, _profile, _evaluationCellSize, true);
                if (section.IsDegenerate)
                    continue;

                _sampleSections[count] = section;
                _sampleDistances[count] = distance;
                count++;

                if (distance <= section.BankRadius)
                    inEnvelope = true;
                if (section.IsWet(distance))
                    wetSurface = Mathf.Max(wetSurface, section.SurfaceWorldY);
            }

            // PASS ONE: every dig, and the nearest bank candidate. The coarse carve already lowered this ground
            // under a reach's surface, so it IS wet bed even if the fine envelope puts the sample just outside
            // the opening at this station.
            var bankIndex = -1;
            var bankDistance = float.PositiveInfinity;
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
                    continue;
                }

                if (band != RiverSectionBand.Bank || _sampleDistances[k] >= bankDistance)
                    continue;
                bankDistance = _sampleDistances[k];
                bankIndex = k;
            }

            // PASS TWO: the one bank, and only if the dug sample is not wet. A sample below any touching
            // reach's surface is water, so nothing may stand it back up.
            if (bankIndex >= 0 && height >= wetSurface)
                height = _sampleSections[bankIndex].Evaluate(bankDistance, baseline, out _);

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

        /// <summary>Segments that resolved a cross-section on the last bake. Diagnostics for the overlay's cost.</summary>
        public static long LastSegmentsTested;

        /// <summary>
        ///     Segments dismissed by <see cref="Segment.MaxBankRadius" /> before any cross-section was built.
        /// </summary>
        /// <remarks>
        ///     Reported beside <see cref="LastSegmentsTested" /> because the RATIO is the point: a test that never
        ///     builds a section costs one distance, while a test that does resolves four profile lookups per endpoint
        ///     plus the bed radius - and the rejected ones used to pay all of that only to be thrown away by the very
        ///     distance check that now runs first.
        /// </remarks>
        public static long LastSegmentsRejected;

        /// <summary>Resets the overlay's own diagnostics, so a run reports its own numbers.</summary>
        public static void ResetDiagnostics()
        {
            LastSegmentsTested = 0;
            LastSegmentsRejected = 0;
        }
    }
}
