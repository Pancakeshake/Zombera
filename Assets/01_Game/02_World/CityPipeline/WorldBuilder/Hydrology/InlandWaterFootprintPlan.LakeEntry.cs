using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Continues a river's course PAST its source and into the lake it drains, so the two bodies of water actually
    ///     meet instead of touching at a point.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER: *"the spline that connect the lake near its entry it needs to be longer leading into the lake,
    ///     currently the lake is not merging with the river."* Measured (`LAKEEND`), that is exactly literal - the
    ///     source control's nearest lake-ridge point **is its own position**:
    ///     </para>
    ///     <code>
    ///     ctrl=0  pos=(3374,6018)  surfY=111.90  distToRing=0.2  insideLake=True  nearestRingPt=(3374,6018)
    ///     ctrl=1  pos=(3342,6053)  surfY=104.57  distToRing=47.0  insideLake=False
    ///     </code>
    ///     <para>
    ///     A course that STOPS ON the ring can only ever touch the lake at one point: there is no channel and no
    ///     ribbon inside the water for it to merge with. The river cannot merge with a lake it does not enter.
    ///     </para>
    ///     <para>
    ///     THE AUTHORED ASSET IS NOT THE PLACE TO FIX IT, and the reason is architectural rather than stylistic.
    ///     Editing the course asset would fix this one lake on this one route, would be silently discarded the next
    ///     time the route is re-authored, and would have to be redone for every future confluence. Deriving it means
    ///     the authored asset keeps describing the route's INTENT - where the river runs - while the pipeline supplies
    ///     the one thing the intent cannot express, which is how far into the receiving water the course must reach.
    ///     </para>
    ///     <para>
    ///     IT IS ALSO WHY THIS IS SAFE TO DO AT BUILD TIME, WHEN THE LEVEL ANCHOR IS NOT. <c>AnchorRiversToLakes</c>
    ///     had to move to the stage because the repair loop re-solved levels and overwrote it (§7.32). This is
    ///     GEOMETRY: the loop rebuilds the footprint from the same routed course every pass, so the extension is
    ///     recomputed identically each time and never fought over. Doing it here, before the roles and the level
    ///     solve, also means the elevation pass sees the longer reach rather than being corrected afterwards.
    ///     </para>
    ///     <para>
    ///     THE NEW CONTROLS ARE CARVE-SKIPPED **AND** RIBBON-OWNED, and those are two different questions that used to
    ///     have one answer. <c>BuildRiverFeature</c> already marks every control inside a lake outline
    ///     <c>CarveSkipped</c> - *"the lake wins where they meet"* - so the ground stays the lake's bowl. What the
    ///     extension adds is RIBBON, and ribbon is what was missing: the carve has nothing to dig in open water, and
    ///     the merge is a rendering fact, not a terrain one. Digging there would be the §7.64 erasure all over again.
    ///     </para>
    ///     <para>
    ///     BUT <c>CarveSkipped</c> ALSO SILENCED THE RIBBON, which is why the first attempt measured as a total
    ///     no-op. <c>IsRibbonSampleSkipped</c> refused on <c>CarveSkipped</c> and then on <c>IsCarveOwned</c> - two
    ///     reasons, both about CARVING - so every control this method added was refused on sight and the extension
    ///     drew nothing. It needed <see cref="Point.InLakeOverlap" /> to say the ribbon's answer separately, exactly
    ///     as <see cref="Point.InOceanOverlap" /> has always done for the sea.
    ///     </para>
    ///     <para>
    ///     IT RUNS FROM <c>AnchorRiversToLakes</c>, AFTER THE REPAIR LOOP, and not from <c>BuildRiverFeature</c>. The
    ///     level anchor taught this the expensive way (§7.32): anything the loop can rewrite has to be imposed after
    ///     the loop has stopped. The extension copies its level FROM the anchor, so it must also run after it.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     How far past its source a river's course is continued into the lake it drains, in metres.
        /// </summary>
        /// <remarks>
        ///     Sized from the ribbon, not picked: the rendered half-width is ~19.5 m, so the water is ~39 m across, and
        ///     60 m is about one and a half ribbon widths of overlap. That is enough for the two surfaces to be
        ///     unambiguously one body at any viewing angle without pushing the course across a small lake.
        /// </remarks>
        public const float RiverLakePenetrationMeters = 60f;

        /// <summary>
        ///     How close a source must be to a lake ring to be treated as draining it, in metres.
        /// </summary>
        /// <remarks>
        ///     GENEROUS ON PURPOSE, and wider than it looks. The source sits ON the ring in the measured case
        ///     (`distToRing=0.2`), but a re-authored route can end a few cells short, and a river that stops 20 m shy
        ///     of the water is the same defect with a smaller gap. It stays well inside
        ///     <see cref="RiverLakeAnchorSearchMeters" /> so this and the level anchor agree about which lake a source
        ///     belongs to rather than picking different ones.
        /// </remarks>
        private const float RiverLakePenetrationSearchMeters = 40f;

        /// <summary>
        ///     Extends a river's source into the lake it drains. Returns how many controls were added.
        /// </summary>
        /// <remarks>
        ///     THE DIRECTION IS DERIVED FROM THE COURSE ITSELF - the source minus the control below it, continued -
        ///     rather than from the lake's centroid. A centroid heading would swing the entry toward the middle of the
        ///     lake and bend the channel sideways at the mouth; the course's own last direction keeps the river
        ///     entering the way it was authored to.
        /// </remarks>
        private static int ExtendSourceIntoLake(HydrologyPlan plan, Feature feature)
        {
            var points = feature?.Points;
            if (points == null || points.Count < 2 || plan?.Lakes == null || plan.Lakes.Length == 0)
                return 0;

            var source = points[0];
            var lake = FindNearestLake(plan, source.CenterXZ, out var distance);
            if (lake == null || distance > RiverLakePenetrationSearchMeters)
                return 0;

            var back = source.CenterXZ - points[1].CenterXZ;
            var spacing = back.magnitude;
            if (spacing < 0.001f)
                return 0;

            var direction = back / spacing;
            var count = Mathf.Max(1, Mathf.RoundToInt(RiverLakePenetrationMeters / spacing));
            var added = 0;
            // Inserted from the FARTHEST point back to the nearest, so each insert lands at index 0 and the final
            // order runs deepest-in-the-lake first, then the original course unchanged.
            for (var k = count; k >= 1; k--)
            {
                points.Insert(0, new Point
                {
                    CenterXZ = source.CenterXZ + direction * (spacing * k),
                    SurfaceWorldY = lake.SurfaceWorldY,
                    // The whole point of the extension: hold the lake's own surface, so the ribbon arrives level with
                    // the water it is joining instead of stepping down to it.
                    SurfaceFloorWorldY = lake.SurfaceWorldY,
                    TargetWetHalfWidthMeters = source.TargetWetHalfWidthMeters,
                    BedHalfWidthMeters = source.BedHalfWidthMeters,
                    RequestedBedClearanceMeters = source.RequestedBedClearanceMeters,
                    CarveSkipped = true,
                    InLakeOverlap = true,
                });
                added++;
            }

            if (added > 0)
                feature.SurfaceWorldY = points[0].SurfaceWorldY;

            return added;
        }
    }
}
