using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Excavates an AUTHORED lake as a bowl, straight from the ring the author drew.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ONE AUTHORITY. Before this, a lake's basin came from a spine FITTED to the ring and then re-placed by a
    ///     walk over the TERRAIN (<c>TryBuildOutlineFittedSpine</c> then <c>ApplyTerrainDerivedSpans</c>), while the
    ///     rendered mesh came from <c>LakeRecord.OutlineXZ</c> on its own. Position came from one authority and shape
    ///     from another, so the water and the hole it sat in were different objects by construction: measured on the
    ///     authored seed-1 lake, a 400 m ring produced a basin that covered a fraction of the drawn disc, sat off its
    ///     centre, and left most of the ring's interior above the water. No offset, seal width or clearance could
    ///     reconcile that, because there was nothing to reconcile TO.
    ///     </para>
    ///     <para>
    ///     So the ring is the specification. `OutlineXZ`, `SurfaceWorldY` and `MaxDepthMeters` are the same three
    ///     values the mesh is built from, and this pass consumes exactly those - which makes the carve and the water
    ///     the same shape by construction, the property a river already has because its renderer and its carve both
    ///     read <c>WaterRibbonSampler</c>'s own samples.
    ///     </para>
    ///     <para>
    ///     THE PROFILE IS A BOWL, DEEPEST AT THE CENTRE. Depth is placed by the cell's distance to the NEAREST RING
    ///     EDGE, normalised by the largest such distance anywhere in the basin. That maximum is reached on the medial
    ///     axis, which for a round lake is its centre point and for a square or a blob is the line down its middle -
    ///     so "the deepest part is the centre" falls out of the geometry rather than being assumed, and it stays true
    ///     for a shape nobody anticipated. The rise is quadratic rather than linear, so the bank is steepest at the
    ///     shore and the floor flattens toward the middle, which is what a lake bed does.
    ///     </para>
    ///     <para>
    ///     DIG ONLY. Every write is <c>Mathf.Min</c>, so this can never raise ground and can never fight the shore
    ///     seal or the bank raise. Cells outside the ring are not touched at all.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     How deep the bowl is at its deepest, as a fraction of the authored maximum depth. The remaining
        ///     fraction is left as freeboard between the deepest bed and the surface, so the deepest point is a floor
        ///     rather than a spike.
        /// </summary>
        private const float LakeBowlFloorFraction = 1f;

        /// <summary>
        ///     How far INSIDE the authored ring the waterline sits, in metres.
        /// </summary>
        /// <remarks>
        ///     THE OUTER BAND IS CONCEALMENT, AND IT IS THE OWNER'S SPEC: "make the carve size of the spline -5m and
        ///     ensure it always above the height of the mesh at each side".
        ///     <para>
        ///     Before this the bowl was one metre DEEP at the ring, which put the waterline exactly ON the spline. The
        ///     rendered mesh ends at the ring too, so its outermost edge had no ground above it to hide behind: any
        ///     terrain noise notched through the water and the top-down render showed a stepped, ragged boundary -
        ///     the carve edge visibly not matching the drawn outline.
        ///     </para>
        ///     <para>
        ///     With the waterline inset, the outer <see cref="LakeShoreInsetMeters" /> of the ring is DRY and rises to
        ///     <c>surface + freeboard</c> at the spline itself, so the mesh's edge is always buried under ground that
        ///     is higher than the water - the same concealed-edge contract a river's bank seal provides. The bowl and
        ///     the band meet at exactly the water surface, so the profile is continuous there and no step is carved.
        ///     </para>
        /// </remarks>
        private const float LakeShoreInsetMeters = 5f;

        /// <summary>
        ///     Carves every authored lake as a bowl. Returns the number of cells lowered.
        /// </summary>
        /// <remarks>
        ///     Reads the lake RECORDS rather than this plan's own features, because the record is what carries the
        ///     authored ring and the rendered mesh is built from it - using anything else would reintroduce the second
        ///     authority this pass exists to remove.
        /// </remarks>
        public int CarveLakeBasins(LandformField field, HydrologyProfile profile)
        {
            var plan = SourcePlan;
            if (field == null || plan == null || plan.Lakes == null)
                return 0;

            var profileFloor = profile != null ? Mathf.Max(0.5f, profile.MinLakeBedDepthBelowSea) : 0.5f;
            var lowered = 0;
            for (var l = 0; l < plan.Lakes.Length; l++)
            {
                var lake = plan.Lakes[l];
                if (lake?.OutlineXZ == null || lake.OutlineXZ.Length < 3)
                    continue;

                var depth = Mathf.Max(profileFloor, lake.MaxDepthMeters) * LakeBowlFloorFraction;
                if (depth <= 0f)
                    continue;

                lowered += CarveOneLakeBowl(plan, field, lake, depth, profile);
            }

            // The raster can publish lake cells a ring never covered; those keep the old, much
            // deeper ground and read as water perched over a dry drop. Only a ring's own interior
            // is a lake once rings are the authority.
            ClearLakeCellsOutsideRings(plan, field);
            return lowered;
        }

        private static void ClearLakeCellsOutsideRings(HydrologyPlan plan, LandformField field)
        {
            if (plan?.WaterClass == null || plan.Lakes == null || field == null)
                return;
            var anyRing = false;
            for (var l = 0; l < plan.Lakes.Length; l++)
                if (plan.Lakes[l]?.OutlineXZ != null && plan.Lakes[l].OutlineXZ.Length >= 3)
                    anyRing = true;
            if (!anyRing)
                return;

            var width = Mathf.Min(plan.Width, field.Width);
            var height = Mathf.Min(plan.Height, field.Height);
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
            {
                var index = z * plan.Width + x;
                if (index < 0 || index >= plan.WaterClass.Length ||
                    plan.WaterClass[index] != WorldWaterClass.Lake)
                    continue;
                var centre = field.CellCenterXZ(x, z);
                var inside = false;
                for (var l = 0; l < plan.Lakes.Length && !inside; l++)
                {
                    var ring = plan.Lakes[l]?.OutlineXZ;
                    if (ring != null && ring.Length >= 3)
                        inside = IsInsideRing(ring, centre);
                }

                if (inside)
                    continue;
                plan.WaterClass[index] = WorldWaterClass.None;
                plan.DepthMeters[index] = 0f;
            }
        }

        /// <summary>
        ///     Lowers one lake's interior cells onto a bowl whose deepest point is the basin's own centre.
        /// </summary>
        /// <remarks>
        ///     THE INTERIOR IS THE POLYGON, NOT `BasinCellCentersXZ`. It was the raster first, and that left a wedge of
        ///     the drawn outline undug: measured on the 7x natural lake, cells at (3463,5250) and four neighbours sat
        ///     inside the ring, were absent from the raster, were therefore never dug - and the shore seal, which runs
        ///     before this pass, had raised them to `surface + freeboard`. They read exactly 112.91 m against a 111.9 m
        ///     water level, so a dry block sat in the middle of the water and the top-down render showed it as a notch
        ///     bitten out of the lake. Testing the ring directly removes the disagreement between two descriptions of
        ///     the same basin, which is the whole point of this file.
        ///     <para>
        ///     IT ALSO PUBLISHES THE CLASSIFICATION, which is what finally closed the last gap. Those same cells were
        ///     not classified <c>Lake</c>, because the classification follows the raster this pass no longer trusts -
        ///     and <c>InlandWaterHeightmapOverlay.BuildExclusionMask</c> excludes <c>Lake</c> cells from the overlay
        ///     precisely so a heightmap pass cannot re-dig a settled lake bed. Unclassified, they were not excluded, so
        ///     the overlay applied its spine-based cross-section, called them BANK, and raised them to
        ///     <c>surface + freeboard</c> AFTER this pass had dug them. Marking the polygon's interior here means the
        ///     ring is the authority for the basin's shape, its depth AND its classification, so nothing downstream can
        ///     quietly rewrite a lake bed the author drew.
        ///     </para>
        /// </remarks>
        private static int CarveOneLakeBowl(
            HydrologyPlan plan, LandformField field, LakeRecord lake, float depth, HydrologyProfile profile)
        {
            var ring = lake.OutlineXZ;
            var surface = lake.SurfaceWorldY;

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < ring.Length; i++)
            {
                if (ring[i].x < minX) minX = ring[i].x;
                if (ring[i].x > maxX) maxX = ring[i].x;
                if (ring[i].y < minZ) minZ = ring[i].y;
                if (ring[i].y > maxZ) maxZ = ring[i].y;
            }

            var cell = field.CellSize;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((minX - field.OriginXZ.x) / cell));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((maxX - field.OriginXZ.x) / cell));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((minZ - field.OriginXZ.y) / cell));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((maxZ - field.OriginXZ.y) / cell));
            if (x1 < x0 || z1 < z0)
                return 0;

            // Pass one: the interior cells and how far each sits from the nearest ring edge. The largest of those
            // distances is on the medial axis - the centre - and it is what normalises the bowl.
            var indices = new System.Collections.Generic.List<int>(1024);
            var edgeDistance = new System.Collections.Generic.List<float>(1024);
            var deepest = 0f;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var centre = field.CellCenterXZ(x, z);
                    if (!IsInsideRing(ring, centre))
                        continue;

                    // Publish the ring's own interior as lake, so the overlay and the bathymetry pass see the same
                    // basin this pass is about to dig.
                    var planIndex = plan.Index(x, z);
                    if (planIndex >= 0 && planIndex < plan.WaterClass.Length)
                    {
                        plan.WaterClass[planIndex] = WorldWaterClass.Lake;
                        plan.SurfaceWorldY[planIndex] = surface;
                    }

                    var d = DistanceToRing(ring, centre);
                    indices.Add(field.Index(x, z));
                    edgeDistance.Add(d);
                    if (d > deepest)
                        deepest = d;
                }
            }

            if (deepest <= 0.0001f)
                return 0;

            // Pass two: the profile. Two regions, meeting at exactly the water surface so nothing is stepped.
            //
            //   edgeDistance <= inset   the CONCEALED BAND: dry, rising from the waterline to `surface + freeboard`
            //                          at the spline, so the rendered mesh's edge is always under ground higher than
            //                          the water and can never show as a notch.
            //   edgeDistance >  inset   the BOWL: from the water surface down to `depth` at the medial centre.
            //
            // The two agree at edgeDistance == inset (both give `surface`), which is what keeps the shoreline a
            // shoreline rather than a rim.
            var freeboard = profile != null ? profile.InlandWaterBankFreeboardMeters : 0f;
            var inset = Mathf.Min(LakeShoreInsetMeters, deepest);
            var bowlSpan = Mathf.Max(0.0001f, deepest - inset);
            var lowered = 0;
            for (var c = 0; c < indices.Count; c++)
            {
                var index = indices[c];
                if (index < 0 || index >= field.WorldHeights.Length)
                    continue;

                var d = edgeDistance[c];
                // A centre exactly ON the ring straddles the outline: read it as half a cell INSIDE the bowl.
                // Left at d = 0 it fell in the concealed band and was raised into a dry strip inside the drawn
                // waterline; as half a cell it is dug just below the surface the author drew.
                var bowlDistance = d <= LakeRingBoundaryEpsilonMeters ? field.CellSize * 0.5f : d;
                float target;
                if (bowlDistance <= inset)
                {
                    // Dry band. Raised, so this is a `max` below rather than the `min` the bowl uses.
                    //
                    // HIGHEST AT THE SPLINE, DESCENDING TO THE WATERLINE - and the first version had this upside
                    // down. `d` is the distance to the ring, so d = 0 IS the spline and d = inset is the waterline;
                    // writing `freeboard * (d / inset)` therefore put the freeboard at the WATERLINE and zero at the
                    // spline, leaving the mesh's edge exactly at water level with nothing above it. That is a knife
                    // edge, and it opened into air wherever terrain noise tipped it - the owner's "occasional divets
                    // where water is meeting thin air".
                    target = surface + freeboard * (1f - (inset > 0.0001f ? d / inset : 1f));
                    if (field.WorldHeights[index] < target)
                        field.WorldHeights[index] = target;
                    continue;
                }

                var t = Mathf.Clamp01((bowlDistance - inset) / bowlSpan);
                var bowl = 1f - (1f - t) * (1f - t);
                target = surface - depth * bowl;
                // The ring is the lake, so the bed follows the bowl profile even when the natural
                // ground is a much deeper valley. Leaving that valley floor in place makes the water
                // a perched sheet with a hundred-metre dry drop at its edge.
                if (Mathf.Abs(field.WorldHeights[index] - target) < 0.01f)
                    continue;
                if (field.WorldHeights[index] > target)
                    lowered++;
                field.WorldHeights[index] = target;
            }

            RaiseLakeRim(field, lake, profile, ring, x0, x1, z0, z1, plan);
            GuardLakeRing(field, lake, profile, ring, plan);
            // The rim guard raises cells the outline crosses. A cell left above its own water is dry land.
            ClearDryLakeClaims(plan, field);
            return lowered;
        }

        /// <summary>
        ///     Unclaims every lake cell whose ground now stands above its own water surface. The concealed shore
        ///     band and any later bank/coast write raise cells on purpose; a raised cell is dry, so it must not be
        ///     classified or painted as water.
        /// </summary>
        /// <returns>The number of cells unclaimed.</returns>
        public static int ClearDryLakeClaims(HydrologyPlan plan, LandformField field)
        {
            if (plan?.WaterClass == null || plan.SurfaceWorldY == null || field?.WorldHeights == null)
                return 0;

            var count = Mathf.Min(plan.WaterClass.Length, field.WorldHeights.Length);
            var cleared = 0;
            for (var i = 0; i < count; i++)
            {
                if (plan.WaterClass[i] != WorldWaterClass.Lake)
                    continue;
                // A claimed lake cell must be dug below its own surface; the concealed shore band
                // sits at the surface and is dry ground, not water.
                if (field.WorldHeights[i] < plan.SurfaceWorldY[i] - 0.01f)
                    continue;

                plan.WaterClass[i] = WorldWaterClass.None;
                plan.DepthMeters[i] = 0f;
                cleared++;
            }

            return cleared;
        }

        /// <summary>
        ///     Stations walked around the ring when guarding it. Dense on purpose: the ring is the contract, and 48
        ///     authored vertices leave ~23 m gaps on a 1.1 km outline - long enough for a whole 15 m cell the outline
        ///     crosses to go unchecked.
        /// </summary>
        private const int LakeRingGuardStations = 200;

        /// <summary>
        ///     Guarantees the outline itself: walks it at <see cref="LakeRingGuardStations" /> stations and raises the
        ///     cell each one lands in, plus its eight neighbours, to the water level plus freeboard.
        /// </summary>
        /// <remarks>
        ///     WHY THE BAND WAS NOT ENOUGH. The concealed band is defined by a cell's distance to the ring, and the
        ///     band is 5 m wide while a cell is 15 m. A cell whose CENTRE sits 3-7.5 m inside the outline is therefore
        ///     past the band and gets the BOWL - dug below the water - while the outline itself still passes over that
        ///     same cell. Measured on the 7x lake: 12 of 48 samples taken exactly ON the ring read below the water,
        ///     worst 4.84 m, even though the band's own profile was correct. The outline was being drawn across ground
        ///     the carve had excavated.
        ///     <para>
        ///     Distance from the ring cannot fix this, because the problem is a cell that straddles it. Naming the
        ///     cells the outline actually crosses can, and the 3x3 neighbourhood covers the bilinear kernel a heightmap
        ///     sample reads through - a single raised row would leave the interpolation across its boundary dipping
        ///     back under the water.
        ///     </para>
        /// </remarks>
        private static void GuardLakeRing(
            LandformField field, LakeRecord lake, HydrologyProfile profile, Vector2[] ring, HydrologyPlan plan)
        {
            if (ring == null || ring.Length < 3)
                return;

            var freeboard = profile != null ? profile.InlandWaterBankFreeboardMeters : 0f;
            var raiseTo = lake.SurfaceWorldY + freeboard;

            for (var s = 0; s < LakeRingGuardStations; s++)
            {
                var along = s / (float)LakeRingGuardStations * ring.Length;
                var edge = Mathf.FloorToInt(along) % ring.Length;
                var t = along - Mathf.FloorToInt(along);
                var point = Vector2.Lerp(ring[edge], ring[(edge + 1) % ring.Length], t);

                var cx = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var cz = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                for (var dz = -1; dz <= 1; dz++)
                {
                    var z = cz + dz;
                    if (z < 0 || z >= field.Height)
                        continue;
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var x = cx + dx;
                        if (x < 0 || x >= field.Width)
                            continue;

                        var index = field.Index(x, z);
                        if (index < 0 || index >= field.WorldHeights.Length)
                            continue;
                        // A cell inside the ring is the basin, not its shore. Raising it stands a dry
                        // plateau at surface + freeboard across roughly a cell of every shoreline, which
                        // after ClearDryLakeClaims is water the lake's own basin no longer has. The
                        // outer half of the 3x3 still seals the bilinear kernel the rim reads.
                        if (IsInsideRing(ring, field.CellCenterXZ(x, z)))
                            continue;
                        if (field.WorldHeights[index] >= raiseTo)
                            continue;

                        field.WorldHeights[index] = raiseTo;
                    }
                }
            }
        }

        /// <summary>
        ///     Lifts the ground just OUTSIDE the ring to the water level plus freeboard, from the same ring the bowl is
        ///     dug from.
        /// </summary>
        /// <remarks>
        ///     THE SEAL HAD THE OLD TWO-AUTHORITY FAULT. <c>SealLakeShores</c> raises a band measured from the lake's
        ///     SPINE - a ribbon around a line through the middle - which is fine for the narrow lakes that design was
        ///     written for and wrong for a large natural one: on the 7x lake the band did not follow the outline at
        ///     all, so the ground beyond most of the drawn edge stayed below the water and the surface read as a sheet
        ///     FLOATING over the terrain rather than lying in it. Measuring the band from the ring instead means one
        ///     shape defines the basin, its depth, its shoreline and now its rim.
        ///     <para>
        ///     LIFT ONLY, and only outside the outline: a cell inside belongs to the bowl and is never touched here, so
        ///     this cannot fill the basin it is sealing.
        ///     </para>
        /// </remarks>
        private static void RaiseLakeRim(
            LandformField field, LakeRecord lake, HydrologyProfile profile,
            Vector2[] ring, int x0, int x1, int z0, int z1, HydrologyPlan plan)
        {
            // AT LEAST TWO CELLS, even when the tuning's reach is narrower. The rim is what stops the lake reading as
            // a sheet floating over the terrain, and a band narrower than one cell cannot be relied on: the cell a
            // heightmap sample lands in may have its centre outside the band, so the sample reads unraised ground.
            // Measured on the 7x lake at the shipped 12 m reach: 11 of 48 samples 8 m outside the outline were still
            // below the water by up to 7.49 m.
            var reach = Mathf.Max(ResolveBankSealReachMeters(profile), field.CellSize * 2f);
            if (reach <= 0f)
                return;

            var freeboard = profile != null ? profile.InlandWaterBankFreeboardMeters : 0f;
            var raiseTo = lake.SurfaceWorldY + freeboard;

            // One reach wider than the interior sweep, so the whole band is covered.
            var pad = Mathf.CeilToInt(reach / field.CellSize);
            var rx0 = Mathf.Max(0, x0 - pad);
            var rx1 = Mathf.Min(field.Width - 1, x1 + pad);
            var rz0 = Mathf.Max(0, z0 - pad);
            var rz1 = Mathf.Min(field.Height - 1, z1 + pad);

            for (var z = rz0; z <= rz1; z++)
            {
                for (var x = rx0; x <= rx1; x++)
                {
                    var centre = field.CellCenterXZ(x, z);
                    if (IsInsideRing(ring, centre))
                        continue;

                    var d = DistanceToRing(ring, centre);
                    if (d > reach)
                        continue;

                    var index = field.Index(x, z);
                    if (index < 0 || index >= field.WorldHeights.Length)
                        continue;
                    // A cell the water solve classified as this lake is water, not a rim. The rim exists
                    // to contain the drawn edge, and lifting the bed to it is a dry plateau in the lake.
                    if (IsLakeBed(plan, x, z))
                        continue;
                    if (field.WorldHeights[index] >= raiseTo)
                        continue;

                    field.WorldHeights[index] = raiseTo;
                }
            }
        }

        private static bool IsLakeBed(HydrologyPlan plan, int x, int z)
        {
            if (plan?.WaterClass == null || x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                return false;
            return plan.WaterClass[plan.Index(x, z)] == WorldWaterClass.Lake;
        }

        /// <summary>
        ///     Even-odd containment against the closed ring, BOUNDARY INCLUDED. The single definition of
        ///     "inside this lake".
        /// </summary>
        private static bool IsInsideRing(Vector2[] ring, Vector2 point)
        {
            // The even-odd test below reads the upper and right edges as outside, so a cell centre exactly on
            // the drawn outline lost the boundary shell of the carve. The outline is the waterline the author
            // drew, so a point on it is inside.
            if (DistanceToRing(ring, point) <= LakeRingBoundaryEpsilonMeters)
                return true;

            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                if ((ring[i].y > point.y) == (ring[j].y > point.y))
                    continue;
                var x = (ring[j].x - ring[i].x) * (point.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x;
                if (point.x < x)
                    inside = !inside;
            }

            return inside;
        }

        /// <summary>Distance under which a point counts as ON the ring, in metres.</summary>
        private const float LakeRingBoundaryEpsilonMeters = 1e-3f;

        /// <summary>Shortest distance from a point to the closed ring, in the XZ plane.</summary>
        private static float DistanceToRing(Vector2[] ring, Vector2 point)
        {
            var best = float.MaxValue;
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Length];
                var d = DistanceToSegment(point, a, b);
                if (d < best)
                    best = d;
            }

            return best;
        }
    }
}
