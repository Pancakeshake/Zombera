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

        /// <summary>
        ///     The ground BEFORE any water carve, exposed so a probe can measure what the carve actually did to it.
        /// </summary>
        /// <remarks>
        ///     Fill and cut cannot be told apart from the finished terrain alone: a raised bank and an untouched hillside
        ///     read the same in a cross-section. Comparing against this separates them, which is the difference between
        ///     "the blend follows the land" and "the blend built an embankment" - and the owner's report was precisely
        ///     *"a huge raised section, not a neat terrain responsive blend"*.
        /// </remarks>
        public float[] PreCarveHeights => _preCarveHeights;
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
            _lakeShores = CollectLakeShores(plan);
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

            // Which coarse cell this sample falls in, for the carve's channel classification.
            _carvedCellIndex = fieldIndex;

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

                // THE RETIRED SECTION NO LONGER GATES THE RIVER PATH, and gating on it was the last thing keeping the
                // two writers apart. `ResolveChannelHeight` derives everything it needs from the segment's own points,
                // but the loop still ran `RiverCrossSection.Interpolate` and skipped any section that came back
                // degenerate - so a segment `RiverCrossSection` could not describe was silently dropped even when the
                // channel profile was perfectly well defined for it.
                //
                // Measured at (1079,7226): `candidates=1` while the carve used the segment 0.1 m away. Segment 99
                // (p99 -> p100, the coastal step) was the one dropped, so the overlay answered with segment 98 and a
                // level of 52.10 instead of 27.30 - a 26.78 m disagreement produced by a check on a code path that is
                // no longer used for anything.
                var reach = Mathf.Max(segment.A.TargetWetHalfWidthMeters, segment.B.TargetWetHalfWidthMeters) +
                            InlandWaterFootprintPlan.RiverLipWidthMeters;
                if (distance > reach)
                {
                    LastSegmentsRejected++;
                    continue;
                }

                _sampleDistances[count] = distance;
                _sampleIndices[count] = index;
                count++;

                if (distance <= reach)
                    inEnvelope = true;
            }

            // PASS ONE: the channel, from the SAME profile the coarse carve writes, and the nearest bank candidate.
            // IT USED TO EVALUATE `RiverCrossSection` - the retired bank logic - and apply it with `Mathf.Min`, which
            // made the overlay a SECOND AUTHORITY over the same ground at ten times the resolution. Measured on the
            // seed-1 inlet, three stations of one channel read 5.4 m, 2.0 m and 12.85 m deep: the coarse pass wrote a
            // consistent profile and the overlay re-interpreted it, and because `Mathf.Min` cannot raise it also
            // re-dug channels the coarse pass had deliberately filled. Both writers now call the same function, so
            // there is nothing left for them to disagree about.
            // THE LIP IS ONLY ALLOWED WHERE THE CARVE ACTUALLY CARVED.
            //
            // This is the fix that the first attempt missed. Suppressing the lip on a carved cell changed NOTHING -
            // the trace came back byte-identical at 115/99/105 - and that told us the failing cell had never been
            // carved at all. (1079,7226) sits OUTSIDE the carve's 70 m corridor but INSIDE the overlay's reach, which
            // is the old cross-section's BankRadius and larger. So the carve did not write it, the overlay applied a
            // lip, and the lip's `max(natural, rim)` RAISED ground the coarse field held 26.79 m lower - with no carve
            // to counter it because the carve had never been there.
            //
            // Two writers disagreeing about where the corridor ENDS, rather than about what it contains. A rim is part
            // of a channel, so the overlay may only build one next to ground the carve actually cut.
            var carvedHere = _carvePlan != null && _carvePlan.WasCarvedAsChannel(_carvedCellIndex);
            var lipAllowed = carvedHere || AnyNeighbourCarvedAsChannel();

            LastCandidateCount = count;
            LastWinningSegmentIndex = -1;
            LastWinningDistance = 0f;
            LastWinningLevel = 0f;
            LastWinningWasLip = false;

            var channelTarget = float.NaN;
            var lipTarget = float.NaN;
            var lipDistance = float.PositiveInfinity;
            for (var k = 0; k < count; k++)
            {
                var segment = segments[_sampleIndices[k]];
                if (segment?.A == null || segment.B == null)
                    continue;

                var t = InlandWaterFootprintPlan.ProjectOnto(segment.A, segment.B, position);
                var y = InlandWaterFootprintPlan.ResolveChannelHeight(
                    segment.A, segment.B, t, _sampleDistances[k], baseline, out var outside, out var isLip);
                if (outside)
                    continue;

                if (isLip)
                {
                    if (!lipAllowed)
                        continue;

                    // NEAREST SEGMENT WINS, NOT THE HIGHEST - the same rule the coarse pass already applies, and the
                    // absence of it here was the wall the owner photographed.
                    //
                    // `y > lipTarget` looks harmless and is not. The band is 30 m wide and the controls are ~28 m
                    // apart, so a sample on the bank is inside SEVERAL bands at once - and a segment 60 m away has
                    // this sample at the far END of its band, where `smoothstep(across)` has already reached 1 and
                    // the value IS the pre-carve hillside. Taking the maximum therefore hands the sample that
                    // hillside, one metre out from the water.
                    //
                    // Measured on the seed-1 inlet's MID reach, right bank: ground read 0.26 m below the water at
                    // +18 m and 7.62 m ABOVE it at +21 m, a 9.26 m climb in five metres (worst step 3.20 m between
                    // samples 1.005 m apart) while the carve's own field over the same span moved 1.30 m. The
                    // `field` column proved the coarse raster was innocent and `owner=bake only` proved the fine
                    // overlay was not - and the coarse pass had ALREADY been fixed for exactly this, with
                    // `lipDistance`. One rule, two writers, applied to one of them.
                    if (_sampleDistances[k] < lipDistance)
                    {
                        lipDistance = _sampleDistances[k];
                        lipTarget = y;
                        LastWinningSegmentIndex = _sampleIndices[k];
                        LastWinningDistance = _sampleDistances[k];
                        LastWinningLevel = Mathf.Lerp(segment.A.SurfaceWorldY, segment.B.SurfaceWorldY, t);
                        LastWinningWasLip = true;
                    }

                    continue;
                }

                if (float.IsNaN(channelTarget) || y < channelTarget)
                {
                    channelTarget = y;
                    LastWinningSegmentIndex = _sampleIndices[k];
                    LastWinningDistance = _sampleDistances[k];
                    LastWinningLevel = Mathf.Lerp(segment.A.SurfaceWorldY, segment.B.SurfaceWorldY, t);
                    LastWinningWasLip = false;
                }
            }

            // The channel is SET, not dug down to, for the same reason the coarse pass sets it: on ground already
            // below the water a `Min` does nothing, and the channel is never carved at all.
            //
            // AND THE BANK IS SET TOO. It used to be raise-only (`lipTarget > height`), which looked harmless and was
            // not: on the HIGH side of the channel the blended bank sits BELOW the ground, so the test rejected it,
            // `height` stayed at the coarse field's own value, and the fine bake inherited the 15 m carve's staircase
            // verbatim - the serrated, tooth-edged channel the owner photographed. The overlay's whole purpose here is
            // to resolve the channel edge at HEIGHTMAP resolution instead of cell resolution, and on the one side where
            // that matters most it was declining to write.
            //
            // The guard against the overlay building a bank where the carve never went is `lipAllowed` above - a
            // corridor test, which is the right shape for it. Raise-only was never that guard; it was a second,
            // accidental one that only worked on the low side.
            if (!float.IsNaN(channelTarget))
                height = channelTarget;
            else if (!float.IsNaN(lipTarget))
                height = lipTarget;

            LastSegmentsTested += count;
            return height;
        }

        /// <summary>
        ///     Diagnostics for the last <see cref="Resolve(float, float, float)" /> call: how many candidate segments
        ///     were found, which one produced the winning target, and what it classified as.
        /// </summary>
        /// <remarks>
        ///     Added because four fixes to the lip condition produced byte-identical traces and it was impossible to
        ///     tell, from outside, whether the winning candidate was the segment the carve used or a different one.
        ///     Every earlier attempt assumed which segment the overlay resolved; this makes it a number.
        /// </remarks>
        public int LastCandidateCount { get; private set; }
        public int LastWinningSegmentIndex { get; private set; } = -1;
        public float LastWinningDistance { get; private set; }
        public float LastWinningLevel { get; private set; }
        public bool LastWinningWasLip { get; private set; }

        /// <summary>Per-sample scratch for the resolved cross-sections, grown on demand and never per sample.</summary>
        private RiverCrossSection[] _sampleSections = System.Array.Empty<RiverCrossSection>();

        /// <summary>
        ///     The carve's own channel classification, asked for BY INDEX every time rather than cached.
        /// </summary>
        /// <remarks>
        ///     IT USED TO HOLD THE ARRAY, AND THAT WAS THE BUG. `CutRiverChannels` REALLOCATES `CarvedChannelCells` on
        ///     every build, so an overlay that captured the reference kept an older - empty - one and silently treated
        ///     every carved cell as uncarved. Two rounds of fixes to the lip condition changed nothing at all, and the
        ///     reason is that the condition was being evaluated against an array with no `true` in it.
        ///     <para>
        ///     The give-away was that the trace came back BYTE-IDENTICAL - 115/99/105, worst 26.79 m - after two
        ///     opposite changes to the same expression. A number that does not move when its cause is inverted is not
        ///     measuring that cause.
        ///     </para>
        /// </remarks>
        private InlandWaterFootprintPlan _carvePlan;

        /// <summary>
        ///     How far from a carved channel cell the overlay may shape a bank, in coarse cells.
        /// </summary>
        /// <remarks>
        ///     ONE CELL WAS NOT ENOUGH, AND IT IS WHAT SERRATED THE CHANNEL. This is a CORRIDOR test - "may I write a
        ///     bank here at all" - and at one cell it confined every bank the overlay could build to a 15 m strip, so the
        ///     real transition (the carve's own 30 m band, from a 19.5 m half-width out to 49.5 m) was cut off after the
        ///     first cell and the rest kept the carve field's own staircase. Measured on the seed-1 inlet: the channel
        ///     walls came out as a sawtooth trench with near-vertical faces and a jagged top edge, which is the terrain
        ///     the owner photographed - confirmed by hiding the water and rendering the ground alone.
        ///     <para>
        ///     Four cells is 60 m at the production raster, which covers `halfWidth + lip` (49.5 m) and still stops well
        ///     inside the carve's own 70 m corridor - the boundary the original guard was written to respect, when the
        ///     lip could only RAISE ground and a bank outside the corridor was an embankment across untouched terrain.
        ///     </para>
        /// </remarks>
        private const int LipAllowedReachCells = 4;

        /// <summary>True when any coarse cell within <see cref="LipAllowedReachCells" /> was carved as channel.</summary>
        private bool AnyNeighbourCarvedAsChannel()
        {
            if (_carvePlan == null || _carvedFieldWidth <= 0)
                return false;

            var cellX = _carvedCellIndex % _carvedFieldWidth;
            var cellZ = _carvedCellIndex / _carvedFieldWidth;
            for (var dz = -LipAllowedReachCells; dz <= LipAllowedReachCells; dz++)
            {
                for (var dx = -LipAllowedReachCells; dx <= LipAllowedReachCells; dx++)
                {
                    var x = cellX + dx;
                    var z = cellZ + dz;
                    if (x < 0 || z < 0 || x >= _carvedFieldWidth || z >= _carvedFieldHeight)
                        continue;
                    if (_carvePlan.WasCarvedAsChannel(z * _carvedFieldWidth + x))
                        return true;
                }
            }

            return false;
        }

        /// <summary>Coarse field dimensions, needed to walk a cell index back to x/z for the neighbour test.</summary>
        private int _carvedFieldWidth;
        private int _carvedFieldHeight;

        /// <summary>Index into <see cref="_carvedChannelCells" /> for the sample being resolved.</summary>
        private int _carvedCellIndex = -1;

        /// <summary>Per-sample scratch for each candidate's segment index, parallel to <see cref="_sampleDistances" />.</summary>
        private int[] _sampleIndices = System.Array.Empty<int>();

        /// <summary>Per-sample scratch for each resolved section's distance, parallel to <see cref="_sampleSections"/>.</summary>
        private float[] _sampleDistances = System.Array.Empty<float>();

        private void EnsureSampleBuffer(int capacity)
        {
            if (_sampleIndices.Length >= capacity)
                return;

            // Grow with headroom so a sample with slightly more segments than the last does not reallocate every time.
            var size = Mathf.Max(capacity, 16);
            _sampleIndices = new int[size];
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
