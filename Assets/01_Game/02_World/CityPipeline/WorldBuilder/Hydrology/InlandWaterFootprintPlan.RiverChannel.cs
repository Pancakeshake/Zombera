using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Cuts a river channel from the spline ALONE, letting the width do all the work and the natural terrain do the rest.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER'S DESIGN, and it replaces the bank machinery outright: *"if the left of the river is higher it should
    ///     rise gently to the existing terrain, if its lower on the right it should rise enough to match the river
    ///     spline but then naturally go lower. We can probably eliminate the bank logic completely and just have the
    ///     width of the spline do the work."*
    ///     </para>
    ///     <para>
    ///     THE OLD BANK LOGIC WAS A SECOND SHAPE FIGHTING THE FIRST. Shoulders, slope limits, raise targets and a seal
    ///     band all described a bank the terrain had not agreed to, and everywhere the two disagreed the result was the
    ///     stepped, over-carved ground the owner photographed. A river does not need a designed bank. It needs a channel
    ///     of a stated width and depth, and then the landscape decides what happens next.
    ///     </para>
    ///     <para>
    ///     THREE REGIONS, and only the first two are written at all:
    ///     <list type="bullet">
    ///     <item><c>d &lt;= halfWidth</c> - the CHANNEL: a ramp from the bed at the centre up to the water surface at the
    ///     edge, dug only where it lies below the natural ground, so a channel crossing a hill cuts a notch rather than
    ///     flattening the hill.</item>
    ///     <item><c>halfWidth &lt; d &lt;= halfWidth + lip</c> - the LIP: a single cell at the water surface plus
    ///     <see cref="RiverLipAboveSurfaceMeters" />, raised only where the natural ground is lower. This is the entire
    ///     remaining edge treatment, and it exists so the rendered ribbon's edge lands on ground at the water level
    ///     instead of over thin air.</item>
    ///     <item>beyond - NOTHING is written except restoring the natural ground, which is what removes the old
    ///     shoulder. A hillside on one side simply stays a hillside; a drop on the other simply falls away.</item>
    ///     </list>
    ///     </para>
    ///     <para>
    ///     THAT RESTORE IS WHY THIS PASS NEEDS THE PRE-CARVE HEIGHTS. It runs last and takes ownership of the whole
    ///     corridor, so the shoulder the old carve raised outside the channel is put back to the ground the landforms
    ///     produced. Without it the old bank would survive underneath the new channel, which is the half-migrated state
    ///     this file exists to end.
    ///     </para>
    ///     <para>
    ///     ASYMMETRY FALLS OUT RATHER THAN BEING COMPUTED. Nothing here asks which side is higher. The left bank is
    ///     whatever the hill already was, because the channel only digs; the right bank is the lip and then the drop,
    ///     because the lip only lifts to the waterline. The two sides of one station are routinely different shapes and
    ///     no code had to decide that.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     How far above the water surface the edge lip sits, in metres. The owner's number: *"meet exactly at the
        ///     same height or 0.1 y above it to not clip."*
        /// </summary>
        public const float RiverLipAboveSurfaceMeters = 0.1f;

        /// <summary>
        ///     How far past the rendered edge the bank blends from the waterline out to the natural ground, in metres.
        /// </summary>
        /// <remarks>
        ///     IT HAS TO BE WIDER THAN A RASTER CELL, and that is the whole reason the bank was terraced. This band used
        ///     to be 12 m and it used to hold the ground FLAT at `rim` - one cell's worth of intent on a 15 m raster, so
        ///     the step it existed to remove was simply quantized into the next cell instead: a wall of `natural - rim`
        ///     metres, which on the seed-1 inlet's hillsides is 10-25 m, drawn as the vertical stripes the owner
        ///     photographed. A blend needs at least two cells to be representable at all, so the band is 2 cells of the
        ///     production raster - and the profile that used to be a shelf is now a ramp.
        /// </remarks>
        public const float RiverLipWidthMeters = 30f;

        /// <summary>
        ///     The last stretch at the LAKE end where nothing is written at all, in metres - exposed so a probe can
        ///     reproduce the carve's own taper arithmetic rather than approximating it.
        /// </summary>
        public const float RiverLakeEndSuppressMeters = 10f;

        /// <summary>How far the channel takes to reach full depth from the suppression boundary, in metres.</summary>
        public const float RiverLakeEndTaperMeters = 120f;

        /// <summary>
        ///     The channel's height at a station, from the spline width alone - the ONE definition, shared by the coarse
        ///     carve and by the heightmap overlay.
        /// </summary>
        /// <remarks>
        ///     Both writers have to agree or the finer one silently re-interprets the coarser: measured on the seed-1
        ///     inlet, three stations of one channel read 5.4 m, 2.0 m and 12.85 m deep because the overlay re-evaluated
        ///     them with the retired <c>RiverCrossSection</c> and, being a <c>Mathf.Min</c>, could not fill. Sets
        ///     <paramref name="outside" /> when the sample is beyond the channel's reach, and <paramref name="isLip" />
        ///     when it is in the raised band just outside it.
        /// </remarks>
        public static float ResolveChannelHeight(
            Point a, Point b, float t, float distance, float natural, out bool outside, out bool isLip)
        {
            var half = Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t);
            var level = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);
            var rim = level + RiverLipAboveSurfaceMeters;

            if (distance <= half)
            {
                var bedHalf = Mathf.Lerp(a.BedHalfWidthMeters, b.BedHalfWidthMeters, t);
                var clearance = Mathf.Lerp(a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t);
                var ramp = Mathf.Clamp01((distance - bedHalf) / Mathf.Max(0.0001f, half - bedHalf));
                outside = false;
                isLip = false;
                return Mathf.Lerp(level - clearance, rim, ramp * ramp * (3f - 2f * ramp));
            }

            if (distance <= half + RiverLipWidthMeters)
            {
                // THE BANK IS A RAMP, NOT A LEDGE. The channel edge is an absolute height (the waterline plus a
                // tenth); the world outside the corridor is the natural ground; something has to join them, and
                // holding the ground flat across the band only moves the step to the band's outer edge. Blending
                // across the whole band makes both joins continuous - at the edge it IS the waterline, and at the
                // band's end it IS the natural ground - so the bank reads as a cut in the hillside rather than as a
                // wall beside it, whichever side of the water the hill is on.
                //
                // BUT A SINGLE RAMP DOES ONLY ONE OF THE BANK'S TWO JOBS, and §7.69 is the measurement of the half
                // it was missing. Going straight from `rim` to `natural` is right where the land is HIGH: the blend
                // rises, `natural` is above the waterline, and the ribbon's edge sits on ground in both directions.
                // Where the land is LOW it is wrong in a way that does not show up on the bank at all - the blend
                // crosses the waterline partway out and puts the rest of the band UNDER the river, so the rendered
                // edge hangs over a drop. `river-carve` read `proud 64, worst 23.50 m` on exactly that.
                //
                // SO THE BAND IS TWO LEGS. The inner half carries the edge from `rim` down to the waterline and
                // stops there, which is what keeps the water in its channel; the outer half carries it from the
                // waterline back to the natural ground, which is what stops the band ending in a step. Both legs are
                // smoothsteps of the same width, so the section is continuous, and the outer leg still lands exactly
                // on `natural` at the band's end - the property that made the single ramp work in the first place.
                //
                // ON HIGH GROUND THIS IS THE SINGLE RAMP IT ALWAYS WAS, and gating it there was worth 91 stations.
                //
                // Splitting the band UNCONDITIONALLY steepens the climb - the ground reaches the hillside by half
                // the band instead of across the whole width - and `river-carve` priced that at **91 stations lost
                // from "meeting the water" for 14 gained in "proud"**, which is a bad trade. Only ground BELOW the
                // water needs the second leg; ground above it was never the problem.
                //
                // The rule switches on `natural` against `level`, and that is continuous: as `natural` approaches
                // `level` from either side the two shapes differ by at most `rim - level` = 0.1 m, which is the
                // freeboard the profile already carries.
                outside = false;
                isLip = true;
                var across = Mathf.Clamp01((distance - half) / RiverLipWidthMeters);
                if (natural >= level)
                    return Mathf.Lerp(rim, natural, across * across * (3f - 2f * across));

                if (across <= 0.5f)
                {
                    var inner = across * 2f;
                    return Mathf.Lerp(rim, level, inner * inner * (3f - 2f * inner));
                }

                var outer = (across - 0.5f) * 2f;
                return Mathf.Lerp(level, natural, outer * outer * (3f - 2f * outer));
            }

            outside = true;
            isLip = false;
            return float.NaN;
        }

        /// <summary>Projects a point onto a station pair, returning the clamped parameter along it.</summary>
        public static float ProjectOnto(Point a, Point b, Vector2 p)
        {
            var ab = b.CenterXZ - a.CenterXZ;
            var lengthSq = ab.sqrMagnitude;
            return lengthSq < 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a.CenterXZ, ab) / lengthSq);
        }

        /// <summary>
        ///     How far either side of the spine this pass claims ownership of, in metres, so the old bank shoulder can be
        ///     restored to natural ground. Must exceed the widest reach the retired bank logic had.
        /// </summary>
        public const float RiverCorridorMarginMeters = 70f;

        /// <summary>
        ///     The last stretch at the LAKE end where nothing is written at all, in metres. The owner: *"the end of the
        ///     spline still needs to not carve terrain, say the last 10m of the spline."*
        /// </summary>
        /// <remarks>
        ///     That ground belongs to the lake. The lake's bowl, its inset shoreline and its ring guard have all already
        ///     decided it, and a channel that carves right up to the ring cuts a notch across the water's own edge -
        ///     which is exactly what the junction render showed. Leaving it untouched lets the two features meet with
        ///     the lake's shore intact. Declared once, above, so a probe reproduces the carve's own arithmetic.
        /// </remarks>

        /// <summary>
        ///     How far the channel takes to reach full depth from the suppression boundary, in metres. The owner:
        ///     *"make the carve in the centre of the spline taper so it decreases into the lake, blend with the existing
        ///     lake edges."*
        /// </summary>
        /// <remarks>
        ///     Without this the bed arrives at the lake at full depth and stops, so the junction is a step rather than a
        ///     confluence. Tapering the DEPTH - not the width - keeps the channel's drawn edges where the spline says
        ///     they are while the bed rises to meet the lake's own floor.
        /// </remarks>

        /// <summary>
        ///     Cells this pass carved as CHANNEL, so the heightmap overlay cannot reclassify them as LIP.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     IT IS REALLOCATED ON EVERY BUILD, AND THAT WAS ITSELF A BUG. The overlay used to hold a reference to this
        ///     array, so after a rebuild it kept the PREVIOUS - empty - one and treated every carved cell as uncarved.
        ///     Two opposite fixes to the overlay's lip condition produced byte-identical traces because the condition
        ///     was reading an array with no `true` in it at all. It is read through <see cref="WasCarvedAsChannel" />
        ///     for that reason, and the lesson generalises: a published array a consumer CACHES is a staleness bug
        ///     waiting for its first rebuild.
        ///     </para>
        ///     <para>
        ///     The classification itself is what settles the two-authority problem at the source: a cell this pass
        ///     carved is channel, and the overlay may refine the profile WITHIN that decision but may not overturn it.
        ///     </para>
        /// </remarks>
        public bool[] CarvedChannelCells { get; private set; }

        /// <summary>
        ///     The profile at a cell's centre, and whether this pass carved it. Null until <see cref="CutRiverChannels" />
        ///     has run.
        /// </summary>
        public bool WasCarvedAsChannel(int cellIndex) =>
            CarvedChannelCells != null && cellIndex >= 0 && cellIndex < CarvedChannelCells.Length &&
            CarvedChannelCells[cellIndex];

        /// <summary>
        ///     Rebuilds every river channel from its spline width, and restores natural ground outside it.
        ///     Returns the number of cells whose height this pass changed.
        /// </summary>
        /// <remarks>
        ///     Driven by this plan's own river FEATURES rather than by <c>HydrologyPlan.Rivers</c>, so the width, the
        ///     surface and the bed are the same values the footprint and the renderer already agree on - the centreline
        ///     is the very spine the acceptance probe measures.
        /// </remarks>
        public int CutRiverChannels(LandformField field, HydrologyProfile profile, float[] naturalHeights)
        {
            var plan = SourcePlan;
            if (field == null || plan == null || naturalHeights == null)
                return 0;
            if (naturalHeights.Length != field.WorldHeights.Length)
                return 0;

            // WHERE A RIVER MEETS A LAKE, THE LAKE WINS. The owner's instruction: "the bits that meet the lake don't
            // need terrain blending as well." A lake already owns its basin - the bowl, the inset shoreline and the
            // ring guard all describe it - and letting the channel's ramp and lip write over that would carve a second,
            // contradictory edge across the water's own shore. So the corridor simply declines to write inside any
            // lake outline, and the two features meet at the ring rather than one cutting into the other.
            var lakeRings = CollectLakeRings(plan);

            var changed = 0;
            CarvedChannelCells ??= new bool[field.WorldHeights.Length];
            if (CarvedChannelCells.Length != field.WorldHeights.Length)
                CarvedChannelCells = new bool[field.WorldHeights.Length];
            else
                System.Array.Clear(CarvedChannelCells, 0, CarvedChannelCells.Length);

            for (var f = 0; f < Features.Count; f++)
            {
                var feature = Features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                changed += CutOneRiver(field, feature, naturalHeights, lakeRings, CarvedChannelCells);
            }

            return changed;
        }

        /// <summary>The authored lake outlines, so the river corridor can yield to them.</summary>
        private static System.Collections.Generic.List<Vector2[]> CollectLakeRings(HydrologyPlan plan)
        {
            var rings = new System.Collections.Generic.List<Vector2[]>(4);
            if (plan?.Lakes == null)
                return rings;

            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var outline = plan.Lakes[i]?.OutlineXZ;
                if (outline != null && outline.Length >= 3)
                    rings.Add(outline);
            }

            return rings;
        }

        /// <summary>
        ///     One river: classify every cell in its corridor, then write the three regions in one pass so overlaps
        ///     between stamps cannot leave a cell half-treated.
        /// </summary>
        private static int CutOneRiver(
            LandformField field, Feature feature, float[] naturalHeights,
            System.Collections.Generic.List<Vector2[]> lakeRings, bool[] carvedChannelCells)
        {
            var spine = feature.Points;
            var cell = field.CellSize;

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < spine.Count; i++)
            {
                var c = spine[i].CenterXZ;
                if (c.x < minX) minX = c.x;
                if (c.x > maxX) maxX = c.x;
                if (c.y < minZ) minZ = c.y;
                if (c.y > maxZ) maxZ = c.y;
            }

            var margin = RiverCorridorMarginMeters;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((minX - margin - field.OriginXZ.x) / cell));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((maxX + margin - field.OriginXZ.x) / cell));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((minZ - margin - field.OriginXZ.y) / cell));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((maxZ + margin - field.OriginXZ.y) / cell));
            if (x1 < x0 || z1 < z0)
                return 0;

            var width = x1 - x0 + 1;
            var depth = z1 - z0 + 1;
            var inside = new bool[width * depth];
            var lip = new bool[width * depth];
            var suppressed = new bool[width * depth];
            var target = new float[width * depth];
            var surface = new float[width * depth];
            // Nearest-segment bookkeeping for the bank band: which claiming segment is closest to each lip cell.
            var lipDistance = new float[width * depth];
            for (var i = 0; i < lipDistance.Length; i++)
                lipDistance[i] = float.PositiveInfinity;

            StampSegments(field, naturalHeights, spine, cell, x0, z0, width, depth, inside, lip, suppressed, target, surface, lipDistance);
            return CommitCorridor(
                field, naturalHeights, x0, z0, width, depth, inside, lip, suppressed, target, surface, lakeRings,
                carvedChannelCells);
        }

        /// <summary>Projects every spine segment's channel onto the corridor buffers, keeping the deepest target.</summary>
        private static void StampSegments(
            LandformField field, float[] naturalHeights, System.Collections.Generic.List<Point> spine, float cell,
            int x0, int z0, int width, int depth,
            bool[] inside, bool[] lip, bool[] suppressed, float[] target, float[] surface, float[] lipDistance)
        {
            // Arc length from the LAKE end, which is the first control for an authored course. The taper and the
            // suppression zone are both measured along it, so they follow the channel however it bends.
            var along = 0f;
            var taperSpan = Mathf.Max(0.0001f, RiverLakeEndTaperMeters);
            var suppressSpan = Mathf.Max(0.0001f, RiverLakeEndSuppressMeters);

            for (var i = 0; i < spine.Count - 1; i++)
            {
                var a = spine[i];
                var b = spine[i + 1];
                var ab = b.CenterXZ - a.CenterXZ;
                var lengthSq = ab.sqrMagnitude;
                if (lengthSq < 0.0001f)
                    continue;

                var segmentLength = Mathf.Sqrt(lengthSq);
                var segmentStart = along;
                along += segmentLength;

                var reach = Mathf.Max(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters) + RiverLipWidthMeters;
                var pad = Mathf.CeilToInt(reach / cell);

                var sx0 = Mathf.Max(x0, Mathf.FloorToInt((Mathf.Min(a.CenterXZ.x, b.CenterXZ.x) - field.OriginXZ.x) / cell) - pad);
                var sx1 = Mathf.Min(x0 + width - 1, Mathf.CeilToInt((Mathf.Max(a.CenterXZ.x, b.CenterXZ.x) - field.OriginXZ.x) / cell) + pad);
                var sz0 = Mathf.Max(z0, Mathf.FloorToInt((Mathf.Min(a.CenterXZ.y, b.CenterXZ.y) - field.OriginXZ.y) / cell) - pad);
                var sz1 = Mathf.Min(z0 + depth - 1, Mathf.CeilToInt((Mathf.Max(a.CenterXZ.y, b.CenterXZ.y) - field.OriginXZ.y) / cell) + pad);

                for (var z = sz0; z <= sz1; z++)
                {
                    for (var x = sx0; x <= sx1; x++)
                    {
                        var p = field.CellCenterXZ(x, z);
                        var t = Mathf.Clamp01(Vector2.Dot(p - a.CenterXZ, ab) / lengthSq);
                        var perp = (p - (a.CenterXZ + ab * t)).magnitude;

                        var half = Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t);
                        if (perp > half + RiverLipWidthMeters)
                            continue;

                        // THE TAPER IS PER CELL, NOT PER SEGMENT, and getting that wrong made both features inert.
                        // The first routed segment is 163 m long, so a segment-midpoint measure put its scale at
                        // (81.5-10)/120 = 0.60 for the WHOLE segment: a flat 60% cut with no gradient, and the 10 m
                        // suppression zone never triggered at all because 81.5 m is well past it. Projecting the cell
                        // onto the segment gives its true arc length from the lake end.
                        var cellAlong = segmentStart + t * segmentLength;

                        var buffer = (z - z0) * width + (x - x0);
                        if (cellAlong < suppressSpan)
                        {
                            // A LOWER claim than `inside` or `lip`, so a cell also covered by a live station is still
                            // carved. Suppression only wins where nothing else wants the cell.
                            if (!inside[buffer] && !lip[buffer])
                                suppressed[buffer] = true;
                            continue;
                        }

                        var depthScale = Mathf.Clamp01((cellAlong - suppressSpan) / taperSpan);
                        var level = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);

                        if (perp <= half)
                        {
                            var bedHalf = Mathf.Lerp(a.BedHalfWidthMeters, b.BedHalfWidthMeters, t);
                            var clearance = Mathf.Lerp(
                                a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t) * depthScale;
                            var bedY = level - clearance;

                            // THE RAMP RISES TO THE RIM, NOT TO THE WATERLINE - and that is what removes the drop.
                            //
                            // Ending the ramp at `level` while the lip band sits at `level + 0.1` left a step of
                            // `clearance + 0.1` metres compressed into the single cell between them: measured at a 2 m
                            // clearance, a 2.1 m vertical wall exactly at the channel's edge. The owner's read was
                            // "the river carve goes straight up and down ... not just be a complete drop", and that is
                            // precisely what it was.
                            //
                            // Ending it at the rim instead makes one continuous curve - bed at the centre, rising
                            // through the bank, meeting the lip at the same height it already holds. The section is
                            // then a smooth tunnel along the whole reach, and the depth of it is the clearance.
                            var rim = level + RiverLipAboveSurfaceMeters;
                            var ramp = Mathf.Clamp01((perp - bedHalf) / Mathf.Max(0.0001f, half - bedHalf));
                            var profileY = Mathf.Lerp(bedY, rim, ramp * ramp * (3f - 2f * ramp));

                            if (!inside[buffer] || profileY < target[buffer])
                                target[buffer] = profileY;
                            inside[buffer] = true;
                            surface[buffer] = level;
                        }
                        else if (!inside[buffer])
                        {
                            // THE BANK'S OWN HEIGHT, FROM THE SAME FUNCTION THE OVERLAY USES, so the coarse carve and
                            // the fine bake cannot disagree about the ramp. `natural` is the pre-carve ground: the
                            // blend's far end has to be the ground the landforms produced, not the ground the carve
                            // left, or the band would ratchet on every rebuild.
                            //
                            // FROM THE NEAREST SEGMENT, NOT THE LAST ONE TO STAMP. The band is 30 m wide and the
                            // controls are ~28 m apart, so every cell here is claimed by several segments - and a
                            // segment 60 m away puts this cell at the far end of ITS band, where the blend has already
                            // reached the natural ground. Last-wins therefore wrote the hillside's own height back over
                            // the ramp, one cell out from the water: measured on the mid-reach section, the ground went
                            // from 0.3 m BELOW the water at +18 m to 7.6 m ABOVE it at +21 m, which is the wall.
                            lip[buffer] = true;
                            if (perp < lipDistance[buffer])
                            {
                                lipDistance[buffer] = perp;
                                target[buffer] = ResolveChannelHeight(a, b, t, perp, naturalHeights[field.Index(x, z)],
                                    out _, out _);
                                surface[buffer] = level;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        ///     Writes the corridor: channel where it is below natural, lip where natural is short of the water, and
        ///     NATURAL everywhere else - which is what retires the old bank.
        /// </summary>
        private static int CommitCorridor(
            LandformField field, float[] naturalHeights, int x0, int z0, int width, int depth,
            bool[] inside, bool[] lip, bool[] suppressed, float[] target, float[] surface,
            System.Collections.Generic.List<Vector2[]> lakeRings, bool[] carvedChannelCells)
        {
            var changed = 0;
            for (var z = z0; z < z0 + depth; z++)
            {
                for (var x = x0; x < x0 + width; x++)
                {
                    var buffer = (z - z0) * width + (x - x0);
                    var index = field.Index(x, z);
                    if (index < 0 || index >= field.WorldHeights.Length)
                        continue;

                    // Inside a lake: the lake owns this ground, so write nothing at all. Not even the natural restore -
                    // the lake's own carve and ring guard have already decided this cell, and restoring natural here
                    // would undo them.
                    //
                    // AND THE SAME GOES FOR A BAND AROUND THE RING, because the lake's work does not stop at its
                    // outline. The shore seal, the rim raise and the ring guard all write OUTSIDE the ring, in a band
                    // about 12 m wide - and this pass restores PRE-CARVE natural ground everywhere in its corridor that
                    // it does not carve. So wherever the river's 70 m corridor overlapped that band, the carve put the
                    // hillside back exactly where the lake had raised it, and the owner saw the terrain "carved down at
                    // the join": the lake's edge was not cut by the channel, it was ERASED by the restore.
                    //
                    // The guard is generous on purpose - 16 m covers the lake's 12 m band plus a raster cell of slack -
                    // and it costs the channel nothing that matters: the bed already rises to the lake over the 120 m
                    // taper and stops 10 m short of the ring, so the river meets the lake through the lake's own shore
                    // rather than cutting a notch across it.
                    var centre = field.CellCenterXZ(x, z);
                    if (IsInsideAnyLake(lakeRings, centre) || IsWithinLakeGuard(lakeRings, centre))
                        continue;

                    // The suppressed stretch at the lake end: write nothing, so the channel simply stops and the lake's
                    // shore is left exactly as the lake made it.
                    if (suppressed[buffer] && !inside[buffer] && !lip[buffer])
                        continue;

                    var natural = naturalHeights[index];
                    float desired;
                    if (inside[buffer])
                    {
                        carvedChannelCells[index] = true;
                        // SET, DO NOT MERELY DIG - and this is the difference between a channel and a flooded canyon.
                        //
                        // This was `Mathf.Min(natural, target)`, which only ever lowers. On ground that is already
                        // below the water it therefore does NOTHING, and the river's level plane simply floods the
                        // natural valley to whatever height the solver chose. Measured across the seed-1 inlet:
                        //
                        //     control 300   bed ground  94.81   surface 110.35   -> 15.5m below the water
                        //     control 500   bed ground  90.61   surface 110.35   -> 19.7m below
                        //     control 700   bed ground  96.21   surface 109.06   -> 12.9m below
                        //
                        // A 15-metre-deep, near-vertical canyon wall crossing a flat water plane is what the owner
                        // described as "the river carve goes straight up and down". The channel was never carved at
                        // all - the water was lying in a hole the landforms happened to leave.
                        //
                        // Writing the profile absolutely gives the reach the section the spline describes: a bed a
                        // metre or two under the water, rising smoothly to the rim, and a cutting where it crosses
                        // high ground. Outside the width the natural ground is restored untouched, so each bank is
                        // still whatever the landscape was - that part of the earlier design was right and stays.
                        desired = target[buffer];
                    }
                    else if (lip[buffer])
                    {
                        // The blended bank the stamp computed. It is already `rim` at the channel edge and `natural`
                        // at the band's end, so no `Max` against natural is wanted here - that would flatten the ramp
                        // back onto the ground and restore the step.
                        desired = target[buffer];
                    }
                    else
                    {
                        // Beyond the channel: natural ground, restored. This is what removes the old shoulder.
                        desired = natural;
                    }

                    if (Mathf.Abs(field.WorldHeights[index] - desired) < 0.0001f)
                        continue;

                    field.WorldHeights[index] = desired;
                    changed++;
                }
            }

            return changed;
        }

        /// <summary>
        ///     How far outside a lake's ring the river's carve leaves the ground alone, in metres.
        /// </summary>
        /// <remarks>
        ///     The lake's shore seal, rim raise and ring guard all write outside the ring, in a band about 12 m wide.
        ///     This pass restores PRE-CARVE natural ground across its whole corridor, so without this guard it puts the
        ///     hillside back exactly where the lake raised it - the terrain "carved down at the join" the owner
        ///     photographed, which was an ERASURE rather than a cut. 16 m is the lake's band plus a raster cell of
        ///     slack.
        /// </remarks>
        public const float LakeJoinGuardMeters = 16f;

        /// <summary>True when a point lies inside the band around any lake ring that the lake itself owns.</summary>
        private static bool IsWithinLakeGuard(System.Collections.Generic.List<Vector2[]> rings, Vector2 point)
        {
            if (rings == null)
                return false;

            for (var r = 0; r < rings.Count; r++)
            {
                var ring = rings[r];
                if (ring != null && ring.Length >= 3 && DistanceToRing(ring, point) <= LakeJoinGuardMeters)
                    return true;
            }

            return false;
        }

        /// <summary>Even-odd containment against every lake outline. The same test the lake bowl uses.</summary>
        private static bool IsInsideAnyLake(System.Collections.Generic.List<Vector2[]> rings, Vector2 point)
        {
            if (rings == null)
                return false;

            for (var r = 0; r < rings.Count; r++)
            {
                var ring = rings[r];
                var inside = false;
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                {
                    if ((ring[i].y > point.y) == (ring[j].y > point.y))
                        continue;
                    var x = (ring[j].x - ring[i].x) * (point.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x;
                    if (point.x < x)
                        inside = !inside;
                }

                if (inside)
                    return true;
            }

            return false;
        }
    }
}
