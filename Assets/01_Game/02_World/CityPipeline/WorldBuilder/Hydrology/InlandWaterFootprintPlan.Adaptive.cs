using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Adaptive control-point density. Keyed points (sources, mouths, junctions, lake
    /// connections, major bends, width extrema, elevation transitions) always survive; everything
    /// else is removed while lateral bank error, width interpolation error and height error stay
    /// inside the profile tolerances, and inserted back wherever spacing demands it.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        private const int MaxSpacingRefinements = 4096;

        /// <summary>
        /// Source index handed to inserted controls. Negative so it can never collide with a real
        /// <see cref="RiverPolyline"/> index, keeping the carver's width/clearance lookup unambiguous.
        /// </summary>
        private int _nextInsertedSourceIndex = -1;

        public void ApplyAdaptiveControlPoints(InlandWaterFootprintOptions options)
        {
            var resolved = options.Normalized();
            for (var i = 0; i < _features.Count; i++)
            {
                var feature = _features[i];
                // RIVERS ONLY for simplification. A lake's small, fixed set of straight-spine controls IS
                // the design, and simplification collapses collinear controls - which on a perfectly straight
                // spine means every interior one, leaving just the two endpoints. That silently changed the
                // lake's SHAPE: with only two controls left, dipping one of them (DipLakesUnderHighGround)
                // tilts the ENTIRE water plane instead of producing a local dip, because there is no interior
                // control left to hold the lake's level. Measured on seed 1: lake 13308609463662049896 came
                // out as 2 controls with surfaces 72.64 and 80.36 against a spill level of 88.95 - a 7.7 m
                // slope running the length of the lake, where the hand-authored reference kept four controls
                // and dipped only the one over the city.
                if (feature.IsRiver)
                    SimplifyFeature(feature, resolved);
                EnforceSpacing(feature, resolved);
            }
        }

        /// <summary>
        ///     Minimum distance a repair-inserted control must keep from either neighbour, in metres. Zero
        ///     disables the floor.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY REPAIR NEEDS A FLOOR AT ALL, when the build-time merge already has one. The build's
        ///     <see cref="InlandWaterFootprintOptions.MinPointSpacingMeters" /> is a simplification budget - 300 m
        ///     on the shipped profile - and a repair insert deliberately lands INSIDE a gap, so that bound would
        ///     forbid every insert repair exists to make. The failure is the other direction: repair inserts 256
        ///     controls per pass and re-measures, and a gap it has already halved can be halved again on the next
        ///     pass. Measured on seed 1, the terminal run of river 4707761655080371282 ended with 147 controls
        ///     inside a 40 m circle at 0.27-4.55 m spacing, every one of them Inserted, and the circular pond the
        ///     whole cluster carved at the mouth.
        ///     </para>
        ///     <para>
        ///     HALF A PLANNING CELL, not a whole one. Two controls 15 m apart still describe two different
        ///     stations on either side of a 15 m raster cell, so splitting that gap is real work and must stay
        ///     allowed; an insert 0.3 m from its neighbour changes no excavated cell at all. Half a cell is the
        ///     widest floor that leaves every legitimate insert reachable, and it bounds the control count: a gap
        ///     can be split once and then never again, so the set cannot run away.
        ///     </para>
        /// </remarks>
        public float RepairInsertMinGapMeters { get; set; }

        /// <summary>
        /// Inserts a control point into a feature. Used by the repair pass when the fitted Crest
        /// ribbon drifts past the carved edge tolerance.
        /// </summary>
        public bool InsertPoint(
            ulong stableId,
            int index,
            Vector2 centerXZ,
            float halfWidthMeters,
            float surfaceWorldY,
            PointRole role = PointRole.Inserted)
        {
            if (!_byId.TryGetValue(stableId, out var feature) || feature.Points.Count == 0)
                return false;

            var insertAt = Mathf.Clamp(index, 0, feature.Points.Count);
            if (!HasRoomForInsert(feature.Points, insertAt, centerXZ))
                return false;

            var template = feature.Points[Mathf.Clamp(insertAt, 0, feature.Points.Count - 1)];
            var sourceIndex = _nextInsertedSourceIndex--;
            feature.Points.Insert(insertAt, new Point
            {
                CenterXZ = centerXZ,
                SurfaceWorldY = surfaceWorldY,
                // AN INSERT IS ITS OWN FLOOR. Leaving this unset is what let seven consecutive repair inserts sit at
                // 100.83 m over ground running 35 -> 67 m: with no floor, `EnforceTerrainLevel` skipped them on its
                // first test and nothing ever fitted them, so the carve built a 68.9 m embankment to seat a channel at
                // their level. An insert is placed AT a level, so that level is the bound it has to respect.
                SurfaceFloorWorldY = surfaceWorldY,
                TargetWetHalfWidthMeters = Mathf.Max(0.5f, halfWidthMeters),
                BankShoulderMeters = template.BankShoulderMeters,
                RequestedBedClearanceMeters = template.RequestedBedClearanceMeters,
                // The concealed band and the resolved interior bed radius have to come across too. An insert
                // sits BETWEEN two existing controls and has to be measured like them; leaving these at zero
                // gave every repair-inserted control no burial band and an unresolved bed radius, so the
                // carve and the validator disagreed about the same control. Measured on seed 1: every residual
                // bed-clearance failure after the lake-spine work was on a role=Inserted control.
                ConcealedEdgeMeters = template.ConcealedEdgeMeters,
                BankFreeboardMeters = template.BankFreeboardMeters,
                BedHalfWidthMeters = template.BedHalfWidthMeters,
                DugBedHalfWidthMeters = template.DugBedHalfWidthMeters,
                // The two WIDTH-CONTRACT data come across for the same reason the concealed band does. A control
                // that loses its carve opening silently falls back to its rendered width, so the trench would
                // widen to whatever the ribbon happens to be at exactly the controls repair inserted.
                AuthoredWetHalfWidthMeters = template.AuthoredWetHalfWidthMeters,
                CarveOpeningHalfWidthMeters = template.CarveOpeningHalfWidthMeters,
                InOceanOverlap = template.InOceanOverlap,
                InLakeOverlap = template.InLakeOverlap,
                Role = role,
                SourceIndex = sourceIndex
            });

            // AN INSERT IS WHERE THE COURSE GETS BENT, SO AN INSERT IS WHERE IT IS KEPT STRAIGHT. `HasRoomForInsert`
            // guards the gap; nothing guarded the SHAPE, and the fold at control 29 is built here - the routed course
            // is simplified to 8 controls and the repair loop densifies it to 105, so a bend tighter than the ribbon's
            // half-width is something this method creates (§7.78). Bounded to the insert and its two neighbours, and
            // only while they violate, so it cannot collapse the course the way a whole-route relaxation did.
            LastInsertCurvatureRepairs += InlandWaterCurvatureLimit.RelaxAroundInsert(feature.Points, insertAt);
            return true;
        }

        /// <summary>Controls moved by the curvature repair at inserts, for diagnostics.</summary>
        public static int LastInsertCurvatureRepairs { get; private set; }

        /// <summary>
        ///     True when the gap this insert would land in is wide enough to be worth splitting. Always true when
        ///     the floor is switched off, so an un-configured plan behaves exactly as it did before.
        /// </summary>
        private bool HasRoomForInsert(List<Point> points, int insertAt, Vector2 centerXZ)
        {
            var floor = RepairInsertMinGapMeters;
            if (floor <= 0f)
                return true;

            var floorSq = floor * floor;
            if (insertAt > 0 && (points[insertAt - 1].CenterXZ - centerXZ).sqrMagnitude < floorSq)
                return false;
            if (insertAt < points.Count && (points[insertAt].CenterXZ - centerXZ).sqrMagnitude < floorSq)
                return false;

            return true;
        }

        private static void SimplifyFeature(Feature feature, in InlandWaterFootprintOptions options)
        {
            var points = feature.Points;
            if (points.Count <= 2)
                return;

            var pinned = CollectPinnedIndices(points);
            if (pinned.Count >= points.Count)
                return;

            var keep = new bool[points.Count];
            for (var i = 0; i < pinned.Count; i++)
                keep[pinned[i]] = true;

            for (var i = 0; i < pinned.Count - 1; i++)
                SimplifySpan(points, pinned[i], pinned[i + 1], options, keep);

            var kept = new List<Point>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                if (keep[i])
                    kept.Add(points[i]);
            }

            if (kept.Count < 2)
                return;

            points.Clear();
            points.AddRange(kept);
        }

        private static List<int> CollectPinnedIndices(List<Point> points)
        {
            var pinned = new List<int>(points.Count) { 0 };
            for (var i = 1; i < points.Count - 1; i++)
            {
                if (points[i].IsPinned)
                    pinned.Add(i);
            }

            pinned.Add(points.Count - 1);
            return pinned;
        }

        /// <summary>
        /// Douglas-Peucker over the combined lateral/width/height error. Runs on an explicit stack
        /// so long river polylines cannot overflow the call stack.
        /// </summary>
        private static void SimplifySpan(
            List<Point> points,
            int from,
            int to,
            in InlandWaterFootprintOptions options,
            bool[] keep)
        {
            if (to - from < 2)
                return;

            var stack = new Stack<(int from, int to)>();
            stack.Push((from, to));
            while (stack.Count > 0)
            {
                var (start, end) = stack.Pop();
                if (end - start < 2)
                    continue;

                var worstIndex = -1;
                var worstError = 1f;
                for (var i = start + 1; i < end; i++)
                {
                    var error = ResolveSpanError(points, start, end, i, options);
                    if (error <= worstError)
                        continue;
                    worstError = error;
                    worstIndex = i;
                }

                if (worstIndex < 0)
                    continue;

                keep[worstIndex] = true;
                stack.Push((start, worstIndex));
                stack.Push((worstIndex, end));
            }
        }

        /// <summary>Normalized error at a point; 1.0 means exactly at tolerance.</summary>
        private static float ResolveSpanError(
            List<Point> points,
            int from,
            int to,
            int index,
            in InlandWaterFootprintOptions options)
        {
            var a = points[from];
            var b = points[to];
            var p = points[index];
            var span = b.CenterXZ - a.CenterXZ;
            var lengthSq = span.sqrMagnitude;
            var t = lengthSq > 1e-6f
                ? Mathf.Clamp01(Vector2.Dot(p.CenterXZ - a.CenterXZ, span) / lengthSq)
                : 0f;

            var lateral = Vector2.Distance(p.CenterXZ, Vector2.Lerp(a.CenterXZ, b.CenterXZ, t));
            var width = Mathf.Abs(p.TargetWetHalfWidthMeters -
                                  Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t));
            var height = Mathf.Abs(p.SurfaceWorldY - Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t));

            return Mathf.Max(
                lateral / options.LateralToleranceMeters,
                Mathf.Max(
                    width / options.WidthToleranceMeters,
                    height / options.HeightToleranceMeters));
        }

        private static void EnforceSpacing(Feature feature, in InlandWaterFootprintOptions options)
        {
            var points = feature.Points;
            if (points.Count < 2)
                return;

            // RIVERS ONLY for the refinement half. A lake's controls are deliberately few and far apart -
            // the straight spine along the major axis IS the design - so a long span between two of them is
            // not a defect to refine away. RefineLongSegments subdivided those ~380 m spans straight back
            // into the many-controls-per-lake shape the straight spine replaced, and each inserted control
            // landed in bed the carve (driven by the original four) had never dug. Measured on seed 1: every
            // residual bed-clearance failure after the lake-spine work was a role=Inserted LAKE control,
            // with a shortfall that DIVERGED across the repair passes (1.44 -> 2.97 -> 3.49 -> 3.67 m)
            // because every pass re-subdivided and re-measured.
            if (feature.IsRiver)
                RefineLongSegments(points, options.MaxPointSpacingMeters);

            // AND RIVERS ONLY FOR THE MERGE TOO, which is the half that was still wrong.
            //
            // MinPointSpacingMeters is the RIVER simplification budget - 300 m on the shipped profile - and applying
            // it to a lake spine deletes the spine. TryBuildOutlineFittedSpine deliberately places a station every
            // LakeOutlineStationSpacingMeters (25 m) so the carve follows the ring the author DREW, and every one of
            // those gaps is far under 300 m, so MergeShortSegments removed all of them and left the two ends.
            //
            // Measured on an authored 24-point circle of radius 200 m: the plan's lake record carried the correct
            // 24-point outline and 550 basin cells, while the FOOTPRINT came out as a 2-point spine with a uniform
            // half-width of 26.1 m. The carve therefore dug a narrow capsule through the middle of a 400 m lake and
            // left the centre above water - the "ring" the owner reported - and because the rendered mesh is built
            // from LakeRecord.OutlineXZ while the carve works from this spine, the water and the basin were different
            // shapes by construction. A 90-degree change to the ring's phase moved the spine but never restored it,
            // which is what ruled out vertex alignment and pointed here.
            //
            // A fitted lake spine is already bounded by MaxLakeSpinePoints (48), so it needs no merge budget to stay
            // small; the "few and far apart" reasoning above describes the STRAIGHT spine this fit replaced.
            if (feature.IsRiver)
            {
                MergeShortSegments(points, options.MinPointSpacingMeters);
                RefineSteepSegments(points);
            }
        }

        // R22: a river cell takes its nearest control's level, lowered only to controls within four cells, so a
        // long steep segment leaves a pool lip standing over its falling bank (s3 cell 388,269: 32 m spill).
        // shortcut: constants, not profile options; promote them if they get tuned.
        private const float MaxRiverSegmentDropMeters = 25f;
        private const float MinSteepSplitMeters = 15f;

        private static void RefineSteepSegments(List<Point> points)
        {
            for (var i = 0; i < points.Count - 1; i++)
            {
                if (Mathf.Abs(points[i].SurfaceWorldY - points[i + 1].SurfaceWorldY) <= MaxRiverSegmentDropMeters)
                    continue;
                if (Vector2.Distance(points[i].CenterXZ, points[i + 1].CenterXZ) < 2f * MinSteepSplitMeters)
                    continue;
                points.Insert(i + 1, InterpolatePoint(points[i], points[i + 1], 0.5f));
                i--;
            }
        }

        private static void RefineLongSegments(List<Point> points, float maxSpacingMeters)
        {
            if (maxSpacingMeters <= 0f)
                return;

            var guard = 0;
            while (guard++ < MaxSpacingRefinements)
            {
                var inserted = false;
                for (var i = 0; i < points.Count - 1; i++)
                {
                    if (Vector2.Distance(points[i].CenterXZ, points[i + 1].CenterXZ) <= maxSpacingMeters)
                        continue;
                    points.Insert(i + 1, InterpolatePoint(points[i], points[i + 1], 0.5f));
                    inserted = true;
                    i++;
                }

                if (!inserted)
                    return;
            }
        }

        private static void MergeShortSegments(List<Point> points, float minSpacingMeters)
        {
            if (minSpacingMeters <= 0f)
                return;

            // R21: every control between the new neighbours must stay in the wet ribbon, not only the one removed.
            // Checking only it let a run of removals cut whole bends off (35-47% of centreline outside the ribbon).
            var before = new List<Point>(points);
            var origin = new List<int>(points.Count);
            for (var k = 0; k < points.Count; k++)
                origin.Add(k);
            for (var i = points.Count - 2; i >= 1 && points.Count > 2; i--)
            {
                if (points[i].IsPinned)
                    continue;
                if (Vector2.Distance(points[i - 1].CenterXZ, points[i].CenterXZ) >= minSpacingMeters)
                    continue;
                // R17: never merge a meander apex away. The chord would leave the course outside the wet ribbon
                // (seed 1: a 600 m chord across a sidehill carved a 43 m fill and left 49% of centreline cells dry).
                if (CutsRibbon(before, origin[i - 1], origin[i + 1]))
                    continue;
                points.RemoveAt(i);
                origin.RemoveAt(i);
            }
        }

        private static bool CutsRibbon(List<Point> before, int from, int to)
        {
            for (var k = from + 1; k < to; k++)
            {
                if (ChordOffset(before[from], before[to], before[k]) > before[k].TargetWetHalfWidthMeters)
                    return true;
            }
            return false;
        }

        private static float ChordOffset(Point a, Point b, Point p)
        {
            var span = b.CenterXZ - a.CenterXZ;
            var lengthSq = span.sqrMagnitude;
            var t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p.CenterXZ - a.CenterXZ, span) / lengthSq) : 0f;
            return Vector2.Distance(p.CenterXZ, a.CenterXZ + span * t);
        }

        private static Point InterpolatePoint(Point from, Point to, float t) => new()
        {
            CenterXZ = Vector2.Lerp(from.CenterXZ, to.CenterXZ, t),
            SurfaceWorldY = Mathf.Lerp(from.SurfaceWorldY, to.SurfaceWorldY, t),
            // The HIGHER of the two, so the inserted control keeps the tighter bound: a floor that is too low lets
            // the clamp cut below the ground, and Max is also the right answer when one side is NegativeInfinity
            // (unbounded) and the other is not.
            SurfaceFloorWorldY = Mathf.Max(from.SurfaceFloorWorldY, to.SurfaceFloorWorldY),
            TargetWetHalfWidthMeters = Mathf.Lerp(
                from.TargetWetHalfWidthMeters, to.TargetWetHalfWidthMeters, t),
            // The WIDTH CONTRACT crosses the interpolation too. A refined control is a real control the carve and
            // the validator both measure, so losing these left it with no carve opening at all - and the opening's
            // accessor then falls back to the rendered width, quietly widening the trench at exactly the controls
            // that segment subdivision inserted.
            RenderedWetHalfWidthMeters = Mathf.Lerp(
                from.ResolveRenderedHalfWidth(), to.ResolveRenderedHalfWidth(), t),
            CarveOpeningHalfWidthMeters = Mathf.Lerp(
                from.CarveOpeningHalfWidthMeters, to.CarveOpeningHalfWidthMeters, t),
            AuthoredWetHalfWidthMeters = Mathf.Lerp(
                from.AuthoredWetHalfWidthMeters, to.AuthoredWetHalfWidthMeters, t),
            InOceanOverlap = from.InOceanOverlap || to.InOceanOverlap,
            InLakeOverlap = from.InLakeOverlap || to.InLakeOverlap,
            DugBedHalfWidthMeters = Mathf.Lerp(
                from.DugBedHalfWidthMeters, to.DugBedHalfWidthMeters, t),
            BankShoulderMeters = Mathf.Max(from.BankShoulderMeters, to.BankShoulderMeters),
            RequestedBedClearanceMeters = Mathf.Max(
                from.RequestedBedClearanceMeters, to.RequestedBedClearanceMeters),
            IsJunction = false,
            Role = PointRole.Inserted
        };
    }
}
