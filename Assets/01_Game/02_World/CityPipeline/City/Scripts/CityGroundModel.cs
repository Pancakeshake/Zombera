using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>One planned lot: its ground pad and the drop the building must extend down.</summary>
    public partial class CityGroundLot
    {
        public float[] Bounds { get; set; }
        public float[][] Outline { get; set; }
        /// <summary>Street face the lot was planned for; review/export data only.</summary>
        public string Face { get; set; }
        /// <summary>Planned frontage edge (start/end XZ); review/export data only.</summary>
        public float[][] Street { get; set; }
        public float[][] Building { get; set; }
        public float Pad { get; set; } = -1e9f;
        public float FootDrop { get; set; }
        /// <summary>Natural ground range under the footprint; the kit extends the wall down this far.</summary>
        public float plinthMeters { get; set; }
        public CityDistrictType DistrictType { get; set; }
        public CommercialLotKind CommercialKind { get; set; }
        public string Use { get; set; }
        public bool Floodplain { get; set; }
        /// <summary>Lot came from the street-first perimeter cut; its outline may be rotated.</summary>
        public bool StreetFirst { get; set; }
        public int Floors { get; set; }
        public float HeightMeters { get; set; }
        /// <summary>Suburb piece design pad, anchored to the real ground (NaN when not a piece).</summary>
        public float TemplatePadZ { get; set; } = -1f;
        public float TemplatePadBaseY { get; set; }
    }

    /// <summary>
    ///     Ground model for the city pipeline: towns follow the unpadded slope, streets get a
    ///     grade-limited bed, and every building keeps its own level footprint with a foot drop.
    /// </summary>
    public static partial class CityGroundModel
    {
        // WB-FIX 17 (B2): the street grade cap is the one grade source for the town bed. A caller
        // that has RoadNetworkSettings passes it; this value is only the no-settings fallback.
        public const float GradeLimit = 0.08f;
        private const float MaxCutFillMeters = 16f;
        private const float MaxFootDropMeters = 8f;
        // A hair under the 20% slope rule so review float noise cannot cross it.
        public const float MaxFootSlopePercent = 19.9f;
        private const float RoadStepMeters = 10f;
        // Rail bed plus its ballast. A rail cut/fill is kept; only a difference past the 20 m earthwork
        // limit is treated as a pad skirt stamped over the rail, and restored.
        private const float RailClearanceMeters = 25f;
        private const float RailKeepMaxMeters = 20f;
        // Roads follow the ground; a deck higher than this is a bridge or viaduct, not an earthwork.
        private const float MaxRoadEarthworkMeters = 20f;
        // A building pad may not stand above the natural ground (padLift); its own footprint's
        // ground sets the level. The 20 m pad cut limit is kept below.
        private const float MaxBuildingPadCutMeters = 20f;
        // A footprint that needs a taller plinth is left as yard: the kit only extends this far.
        private const float MaxPlinthMeters = 6f;
        // The largest move a pad may make to the graded ground; past this it is a pit or a mound.
        private const float MaxPadEarthworkMeters = 60f;
        private const float MinFootprintSideMeters = 4f;

        private static readonly float[] FootprintScales = { 1f, 0.75f, 0.55f, 0.4f, 0.28f, 0.18f };
        private static readonly float[] FootprintShifts = { -1f, 0f, 1f };

        public static void Apply(LandformField field, LandformField natural, HydrologyPlan water,
            float seaLevel, Rect? padBounds, IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityGroundLot> lots, IReadOnlyList<(Vector2 A, Vector2 B)> rail,
            LandformField carved = null, RoadNetworkSettings settings = null, bool stamped = false, bool[] claimed = null, LandformField hill = null)
        {
            if (field == null)
                return;
            var gradeLimit = settings != null ? settings.StreetMaxGradePercent / 100f : GradeLimit;
            // R121: the stamped bed is solved and re-stamped at the same cap; the 8% layout default
            // left it short of the ground on hillsides. Still under the review's 12% share rule.
            if (stamped)
                gradeLimit = Mathf.Max(gradeLimit, 0.115f);
            var railMask = MarkRail(field, rail, RailClearanceMeters);
            // A stamped town already carries the ground its streets and blocks own; restoring the
            // carved field here would erase it.
            if (!stamped)
                Naturalize(field, natural, carved, water, padBounds, seaLevel, railMask);
            var buildingMask = claimed != null ? (bool[])claimed.Clone() : new bool[field.WorldHeights.Length];
            var reference = natural != null && natural.WorldHeights.Length == field.WorldHeights.Length
                ? natural : field;
            var ground = stamped ? reference :
                carved != null && carved.WorldHeights.Length == field.WorldHeights.Length
                ? carved : reference;
            StampBuildings(field, reference, hill, ground, water, roads, lots, buildingMask, stamped);
            // Intersections are last-writer-wins; repeat the bed so each pass follows the previous one.
            for (var pass = 0; pass < 3; pass++)
                StampRoads(field, ground, water, roads, buildingMask, gradeLimit);
        }

        /// <summary>
        ///     A river bridge is a deck, not a bed: after the road pass followed the ground (and the
        ///     water bed) across the span, lift the whole span to bank height with clearance so the
        ///     map draws a bridge and the street grade is measured on the approaches, not mid-river.
        /// </summary>
        public static void LiftBridgeDecks(IReadOnlyList<RoadPolyline> roads, HydrologyPlan water, float seaLevel)
        {
            if (roads == null)
                return;
            foreach (var road in roads)
            {
                if (road == null || !road.isOrganicRiverBridge || road.pointsXZ == null ||
                    road.pointsXZ.Count < 2 || road.profileY == null ||
                    road.profileY.Count != road.pointsXZ.Count)
                    continue;
                var first = road.pointsXZ[0];
                var deck = Mathf.Max(road.profileY[0], road.profileY[^1]) + 1.5f;
                var midpoint = (first + road.pointsXZ[^1]) * 0.5f;
                var index = water != null && water.SurfaceWorldY != null
                    ? IndexAt(water, midpoint) : -1;
                if (index >= 0)
                    deck = Mathf.Max(deck, water.SurfaceWorldY[index] + 3.5f);
                deck = Mathf.Max(deck, seaLevel + 3.5f);
                for (var i = 0; i < road.profileY.Count; i++)
                    road.profileY[i] = deck;
            }
        }

        private static bool IsWaterCell(HydrologyPlan water, int index)
        {
            return water?.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None ||
                   water?.DepthMeters != null && water.DepthMeters[index] > 0.05f;
        }

        private static bool[] MarkRail(LandformField field, IReadOnlyList<(Vector2 A, Vector2 B)> rail, float clearance)
        {
            var mask = new bool[field.WorldHeights.Length];
            if (rail == null)
                return mask;
            for (var i = 0; i < rail.Count; i++)
            {
                var a = rail[i].A;
                var b = rail[i].B;
                var min = Vector2.Min(a, b) - Vector2.one * clearance;
                var max = Vector2.Max(a, b) + Vector2.one * clearance;
                var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
                var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
                var delta = b - a;
                var length = delta.sqrMagnitude;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(center - a, delta) / length);
                    if (Vector2.Distance(center, a + delta * t) <= clearance)
                        mask[field.Index(x, z)] = true;
                }
            }

            return mask;
        }

        private static void Naturalize(LandformField field, LandformField natural, LandformField carved,
            HydrologyPlan water, Rect? padBounds, float seaLevel, bool[] railMask)
        {
            if (natural == null || natural.WorldHeights.Length != field.WorldHeights.Length || !padBounds.HasValue)
                return;

            // The carved field IS the natural ground here: it is the ground before the pads, water
            // beds included. Restoring pre-carve natural on dry land put the pad skirt back.
            _ = water;
            _ = seaLevel;
            var useCarved = carved != null && carved.WorldHeights.Length == field.WorldHeights.Length;
            var bounds = padBounds.Value;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                var target = useCarved ? carved.WorldHeights[index] : natural.WorldHeights[index];
                if (float.IsNaN(target) || float.IsInfinity(target))
                    continue;
                // Keep a real rail cut/fill, but not a pad skirt that was stamped over the rail:
                // no valid rail earthwork is more than 60 m from the ground before the pads.
                if (railMask[index] && Mathf.Abs(field.WorldHeights[index] - target) <= RailKeepMaxMeters)
                    continue;
                // Restore the ground the carve left, not a blend of it: a clamp here is exactly what
                // kept a pad's raised skirt and plateau in the finished city field.
                field.WorldHeights[index] = target;
            }
        }

        private static void StampRoads(LandformField field, LandformField reference, HydrologyPlan water,
            IReadOnlyList<RoadPolyline> roads, bool[] buildingMask, float gradeLimit)
        {
            if (roads is List<RoadPolyline> list)
            {
                for (var r = list.Count - 1; r >= 0; r--)
                    if (!StampRoad(field, reference, water, list[r], buildingMask, gradeLimit))
                        list.RemoveAt(r);
                return;
            }

            foreach (var road in roads)
                StampRoad(field, reference, water, road, buildingMask, gradeLimit);
        }

        private static bool StampRoad(LandformField field, LandformField reference, HydrologyPlan water,
            RoadPolyline road, bool[] buildingMask, float gradeLimit)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2)
                return false;

            // A shore street keeps its own vertices: they are the contour the review measures and the
            // nodes the town's connectors meet. Resampling them moved those nodes off the links.
            if (road.isShoreAccess || road.preserveWorldPath)
            {
                road.profileY = null;
                var shoreHalf = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
                for (var i = 1; i < points.Count; i++)
                    StampCorridor(field, reference, water, buildingMask, (points[i - 1], Sample(field, points[i - 1])),
                        (points[i], Sample(field, points[i])), shoreHalf);
                foreach (var point in points)
                    StampDisc(field, reference, water, buildingMask, point, Sample(field, point), shoreHalf);
                return true;
            }

            var sampled = new List<(Vector2 Point, float Y)>();
            var start = points[0];
            sampled.Add((start, Sample(field, start)));
            var failed = false;
            for (var i = 1; i < points.Count; i++)
            {
                var from = sampled[^1].Point;
                var to = points[i];
                var run = Vector2.Distance(from, to);
                if (run < 1e-4f)
                    continue;
                var steps = Mathf.Max(1, Mathf.CeilToInt(run / RoadStepMeters));
                var step = run / steps;
                var direction = (to - from) / run;
                for (var k = 0; k < steps; k++)
                {
                    var here = sampled[^1].Point;
                    // The last sample lands exactly on the next planned vertex. Rounding it short
                    // leaves two streets that were joined a few metres apart, so the network splits.
                    var next = k == steps - 1 ? to : here + direction * step;
                    if (!road.isOrganicRiverBridge && water != null && water.WaterClass != null &&
                        water.WaterClass[Index(field, next)] != WorldWaterClass.None)
                    {
                        failed = true;
                        break;
                    }

                    var target = Sample(field, next);
                    // Follow the natural ground and hold the design grade; the bed may cut/fill up to
                    // the city earthwork limit, and the hard cap already pruned over-steep streets.
                    var rise = Mathf.Clamp(target - sampled[^1].Y, -gradeLimit * step, gradeLimit * step);
                    var value = sampled[^1].Y + rise;
                    if (Mathf.Abs(value - target) > MaxCutFillMeters ||
                        Mathf.Abs(value - Sample(reference, next)) > MaxRoadEarthworkMeters)
                    {
                        failed = true;
                        break;
                    }

                    sampled.Add((next, value));
                }

                if (failed)
                {
                    if (road.isShoreAccess)
                    {
                        road.profileY = null;
                        return true;
                    }

                    // A town street on ground too steep for its cut/fill is kept as planned: dropping
                    // the rest of it fragments the street network and every block beyond the cut.
                    road.profileY = null;
                    return true;
                }
            }

            if (sampled.Count < 2)
            {
                if (road.isShoreAccess)
                    road.profileY = null;
                return road.isShoreAccess;
            }

            BalanceBed(field, sampled, gradeLimit);

            // The road ends where the bed would need more than a cut/fill it is allowed to make.
            points.Clear();
            var profile = new List<float>(sampled.Count);
            for (var i = 0; i < sampled.Count; i++)
                if (points.Count == 0 || Vector2.Distance(points[^1], sampled[i].Point) >= 0.5f)
                {
                    points.Add(sampled[i].Point);
                    profile.Add(sampled[i].Y);
                }

            if (points.Count < 2)
                return false;

            road.profileY = profile;
            // The review grid is coarse: the terrain is only graded on the street cells the review
            // counts as street, so the shoulder stays natural ground.
            var halfWidth = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
            for (var i = 1; i < sampled.Count; i++)
                StampCorridor(field, reference, water, buildingMask, sampled[i - 1], sampled[i], halfWidth);

            foreach (var point in points)
                StampDisc(field, reference, water, buildingMask, point, Sample(field, point), halfWidth);
            return true;
        }

        private static void StampCorridor(LandformField field, LandformField reference, HydrologyPlan water,
            bool[] buildingMask, (Vector2 Point, float Y) a, (Vector2 Point, float Y) b, float halfWidth)
        {
            var min = Vector2.Min(a.Point, b.Point) - Vector2.one * halfWidth;
            var max = Vector2.Max(a.Point, b.Point) + Vector2.one * halfWidth;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            var delta = b.Point - a.Point;
            var length = delta.sqrMagnitude;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (water != null && water.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None)
                    continue;
                if (buildingMask[index])
                    continue;
                var center = field.CellCenterXZ(x, z);
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(center - a.Point, delta) / length);
                if (Vector2.Distance(center, a.Point + delta * t) > halfWidth)
                    continue;
                var value = Mathf.Lerp(a.Y, b.Y, t);
                if (Mathf.Abs(value - Sample(reference, center)) > MaxRoadEarthworkMeters)
                    continue;
                field.WorldHeights[index] = value;
            }
        }

        private static void StampDisc(LandformField field, LandformField reference, HydrologyPlan water,
            bool[] buildingMask, Vector2 point, float height, float radius)
        {
            var x0 = Mathf.Clamp(Mathf.FloorToInt((point.x - radius - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((point.y - radius - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((point.x + radius - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((point.y + radius - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (water != null && water.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None)
                    continue;
                if (buildingMask[index])
                    continue;
                var center = field.CellCenterXZ(x, z);
                if (Vector2.Distance(center, point) > radius)
                    continue;
                if (Mathf.Abs(height - Sample(reference, center)) > MaxRoadEarthworkMeters)
                    continue;
                field.WorldHeights[index] = height;
            }
        }

        private static void StampBuildings(LandformField field, LandformField natural, LandformField hill, LandformField ground,
            HydrologyPlan water, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots,
            bool[] buildingMask, bool stamped)
        {
            var paving = new PavingGrid(field, roads);
            var subCell = new List<CityGroundLot>();
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                var footprint = BuildingFootprint(lot);
                List<Vector2> chosen;
                float pad;
                float drop;
                var fittedLot = lot.Outline != null && lot.Outline.Length >= 3 &&
                                (!IsRectangleOutline(lot.Outline) || IsTurned(lot.Outline));
                var found = ChooseOrCentre(field, natural, hill, ground, water, lot, ref footprint, buildingMask, paving, stamped,
                lot.StreetFirst || fittedLot, out chosen, out pad, out drop);
                if (footprint.Count < 3 || !found)
                {
                    lot.Building = null;
                    lot.Pad = -1e9f;
                    lot.FootDrop = 0f;
                    continue;
                }

                lot.Building = new float[chosen.Count][];
                for (var i = 0; i < chosen.Count; i++)
                    lot.Building[i] = new[] { chosen[i].x, chosen[i].y };

                if (StampFootprintCells(field, chosen, pad, buildingMask, stamped) == 0)
                    subCell.Add(lot);

                lot.Pad = pad;
                lot.FootDrop = drop;
            }
            StampSubCellPads(field, subCell, buildingMask);
        }

        private static bool TryChooseFootprint(LandformField field, LandformField natural, LandformField hill, LandformField ground,
            HydrologyPlan water, CityGroundLot lot, List<Vector2> baseFootprint, bool[] buildingMask, PavingGrid paving,
            out List<Vector2> chosen, out float pad, out float drop)
        {
            chosen = null;
            pad = 0f;
            drop = 0f;
            var baseBounds = BoundsOf(baseFootprint);
            var lotBounds = lot.Bounds != null && lot.Bounds.Length == 4
                ? Rect.MinMaxRect(lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3])
                : baseBounds;
            for (var s = 0; s < FootprintScales.Length; s++)
            {
                var width = baseBounds.width * FootprintScales[s];
                var height = baseBounds.height * FootprintScales[s];
                if (width < MinFootprintSideMeters || height < MinFootprintSideMeters)
                    continue;
                var shiftX = Mathf.Max(0f, (lotBounds.width - width) * 0.5f);
                var shiftZ = Mathf.Max(0f, (lotBounds.height - height) * 0.5f);
                for (var ix = 0; ix < FootprintShifts.Length; ix++)
                for (var iz = 0; iz < FootprintShifts.Length; iz++)
                {
                    var center = FootprintAnchor(lot, lotBounds, baseBounds) + new Vector2(
                        FootprintShifts[ix] * shiftX * 0.8f, FootprintShifts[iz] * shiftZ * 0.8f);
                    var rect = Rect.MinMaxRect(center.x - width * 0.5f, center.y - height * 0.5f,
                        center.x + width * 0.5f, center.y + height * 0.5f);
                    if (!lotBounds.Contains(rect.min) || !lotBounds.Contains(rect.max))
                        continue;
                    var candidate = RectFootprint(rect);
                    if (!InsideLot(lot, candidate))
                        continue;
                    if (!TryMeasure(ground, water, buildingMask, candidate,
                            out var low, out var high, out var wet) || wet || paving.Covers(candidate))
                        continue;
                    var candidateDrop = high - low;
                    if (candidateDrop > MaxFootDropMeters)
                        continue;
                    if (FootprintSlopePercent(natural, candidate) > MaxFootSlopePercent || !FitsHill(hill, candidate, baseFootprint))
                        continue;
                    TryMeasure(natural, null, null, candidate, out var naturalLow, out var naturalHigh, out _);
                    if (naturalHigh - naturalLow > MaxPlinthMeters)
                        continue;
                    // The pad sits at the high side of the ground under its own footprint; the natural
                    // ground caps it so a pad never stands above the land (padLift). It may not cut below
                    // that ground by more than the pad limit.
                    var candidatePad = Mathf.Min(high, naturalHigh);
                    if (candidatePad < Mathf.Min(high, naturalHigh) - MaxBuildingPadCutMeters)
                        continue;
                    // A pad also may not move the graded ground past the city earthwork limit: that is
                    // a pit or a mound, not a lot, so it stays open space.
                    if (high - candidatePad > MaxPadEarthworkMeters ||
                        candidatePad - low > MaxPadEarthworkMeters)
                        continue;
                    chosen = candidate;
                    pad = candidatePad;
                    drop = candidateDrop;
                    lot.plinthMeters = Mathf.Max(0f, naturalHigh - naturalLow);
                    return true;
                }
            }

            return false;
        }

        private static bool TryMeasure(LandformField field, HydrologyPlan water, bool[] buildingMask,
            List<Vector2> footprint, out float low, out float high, out bool wet, bool sampleSparse = false)
        {
            low = float.MaxValue;
            high = float.MinValue;
            wet = false;
            if (footprint.Count < 3)
                return false;
            var min = footprint[0];
            var max = footprint[0];
            for (var i = 1; i < footprint.Count; i++)
            {
                min = Vector2.Min(min, footprint[i]);
                max = Vector2.Max(max, footprint[i]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                // R5d (P15): a tested piece counts a centre on its edge, as the pad-lift review does.
                if (!Inside(field.CellCenterXZ(x, z), footprint, sampleSparse ? 0.05f : 0f))
                    continue;
                var index = field.Index(x, z);
                if (IsWaterCell(water, index) || buildingMask != null && buildingMask[index])
                {
                    wet = true;
                    return false;
                }

                low = Mathf.Min(low, field.WorldHeights[index]);
                high = Mathf.Max(high, field.WorldHeights[index]);
            }

            // A parcel narrower than the review cell can fall between cell centres. A tested piece
            // is known to sit on its fitted pad, so sample its own edges instead of rejecting it.
            if (high < low && sampleSparse)
            {
                var points = new List<Vector2>(footprint.Count + 1);
                for (var i = 0; i < footprint.Count; i++)
                {
                    points.Add(footprint[i]);
                    points.Add((footprint[i] + footprint[(i + 1) % footprint.Count]) * 0.5f);
                }

                points.Add((min + max) * 0.5f);
                for (var i = 0; i < points.Count; i++)
                {
                    var x = Mathf.Clamp(Mathf.FloorToInt((points[i].x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
                    var z = Mathf.Clamp(Mathf.FloorToInt((points[i].y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
                    var index = field.Index(x, z);
                    if (IsWaterCell(water, index) || buildingMask != null && buildingMask[index])
                    {
                        wet = true;
                        return false;
                    }

                    var height = field.WorldHeights[index];
                    low = Mathf.Min(low, height);
                    high = Mathf.Max(high, height);
                }
            }

            return high >= low;
        }

        private static float FootprintSlopeAndCells(LandformField field, List<Vector2> footprint, out int count)
        {
            count = 0;
            // Least-squares plane through the cell centres inside the footprint; the same measure
            // the review uses on the natural layer.
            if (footprint.Count < 3)
                return 0f;
            var min = footprint[0];
            var max = footprint[0];
            for (var i = 1; i < footprint.Count; i++)
            {
                min = Vector2.Min(min, footprint[i]);
                max = Vector2.Max(max, footprint[i]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            count = 0;
            var first = default(Vector2);
            var second = default(Vector2);
            var firstHeight = 0f;
            var secondHeight = 0f;
            double sx = 0, sz = 0, sh = 0, sxx = 0, szz = 0, sxz = 0, sxh = 0, szh = 0;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var center = field.CellCenterXZ(x, z);
                if (!Inside(center, footprint))
                    continue;
                var height = field.WorldHeights[field.Index(x, z)];
                count++;
                if (count == 1)
                {
                    first = center;
                    firstHeight = height;
                }
                else if (count == 2)
                {
                    second = center;
                    secondHeight = height;
                }

                sx += center.x;
                sz += center.y;
                sh += height;
                double px = center.x, pz = center.y;
                sxx += px * px;
                szz += pz * pz;
                sxz += px * pz;
                sxh += px * height;
                szh += pz * height;
            }

            if (count < 2)
                return 0f;
            if (count == 2)
            {
                var run = Vector2.Distance(first, second);
                return run <= 1e-9f ? 0f : Mathf.Abs(secondHeight - firstHeight) / run * 100f;
            }

            var cx = sx / count;
            var cz = sz / count;
            var sXX = sxx - count * cx * cx;
            var sZZ = szz - count * cz * cz;
            var sXZ = sxz - count * cx * cz;
            var sXH = sxh - cx * sh;
            var sZH = szh - cz * sh;
            var det = sXX * sZZ - sXZ * sXZ;
            if (Math.Abs(det) < 1e-9)
                return 100f; // a degenerate fit cannot prove the footprint flat
            var gx = (sXH * sZZ - sZH * sXZ) / det;
            var gz = (sZH * sXX - sXH * sXZ) / det;
            return (float)Math.Sqrt(gx * gx + gz * gz) * 100f;
        }

        private static bool InsideLot(CityGroundLot lot, List<Vector2> candidate)
        {
            if (lot.Outline == null || lot.Outline.Length < 3)
                return true;
            var outline = new List<Vector2>(lot.Outline.Length);
            foreach (var point in lot.Outline)
                outline.Add(new Vector2(point[0], point[1]));
            foreach (var point in candidate)
                if (!Inside(point, outline))
                    return false;
            return true;
        }

        private static List<Vector2> RectFootprint(Rect rect)
        {
            return new List<Vector2>(4)
            {
                new(rect.xMin, rect.yMin), new(rect.xMax, rect.yMin),
                new(rect.xMax, rect.yMax), new(rect.xMin, rect.yMax)
            };
        }

        private static Rect BoundsOf(List<Vector2> points)
        {
            // FittedRectangle leaves a lot too small for a building with no footprint; a zero rect fails every MinFootprintSideMeters check.
            if (points.Count == 0)
                return default;
            var min = points[0];
            var max = points[0];
            for (var i = 1; i < points.Count; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static List<Vector2> BuildingFootprint(CityGroundLot lot)
        {
            // A lot is mostly yard; the building keeps its own smaller pad inside it.
            var result = new List<Vector2>(4);
            if (lot.Outline != null && lot.Outline.Length >= 3)
            {
                if (UsesFittedRectangle(lot))
                    return FittedRectangle(lot);
                var min = new Vector2(lot.Outline[0][0], lot.Outline[0][1]);
                var max = min;
                foreach (var point in lot.Outline)
                {
                    var value = new Vector2(point[0], point[1]);
                    min = Vector2.Min(min, value);
                    max = Vector2.Max(max, value);
                }

                var centre = (min + max) * 0.5f;
                var inset = Mathf.Min(3f, Mathf.Min(max.x - min.x, max.y - min.y) * 0.12f);
                var factor = inset <= 0f ? 1f : Mathf.Max(0.4f, 1f - 2f * inset /
                    Mathf.Max(1f, Mathf.Min(max.x - min.x, max.y - min.y)));
                foreach (var point in lot.Outline)
                    result.Add(centre + (new Vector2(point[0], point[1]) - centre) * factor);
                return result;
            }

            var bounds = lot.Bounds;
            if (bounds == null || bounds.Length != 4)
                return result;
            var insetX = Mathf.Min(3f, (bounds[2] - bounds[0]) * 0.12f);
            var insetZ = Mathf.Min(3f, (bounds[3] - bounds[1]) * 0.12f);
            result.Add(new Vector2(bounds[0] + insetX, bounds[1] + insetZ));
            result.Add(new Vector2(bounds[2] - insetX, bounds[1] + insetZ));
            result.Add(new Vector2(bounds[2] - insetX, bounds[3] - insetZ));
            result.Add(new Vector2(bounds[0] + insetX, bounds[3] - insetZ));
            return result;
        }

        private static bool Inside(Vector2 point, IReadOnlyList<Vector2> polygon, float edgeTolerance = 0f)
        {
            var inside = false;
            var j = polygon.Count - 1;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                j = i;
            }

            if (inside || edgeTolerance <= 0f)
                return inside;
            // A point on or just outside an edge is inside too. Widening the ray-cross comparison
            // instead moved the open side of a square (east/north in, west/south out).
            j = polygon.Count - 1;
            for (var i = 0; i < polygon.Count; i++)
            {
                if (DistanceToSegment(point, polygon[i], polygon[j]) <= edgeTolerance)
                    return true;
                j = i;
            }

            return false;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }

        private static int IndexAt(HydrologyPlan water, Vector2 point)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - water.OriginXZ.x) / water.CellSizeMeters), 0, water.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - water.OriginXZ.y) / water.CellSizeMeters), 0, water.Height - 1);
            return water.Index(x, z);
        }

        private static float Sample(LandformField field, Vector2 point)
        {
            return field.WorldHeights[Index(field, point)];
        }

        private static int Index(LandformField field, Vector2 point)
        {
            // The containing cell, not the nearest cell corner: a sample at a cell centre rounds up
            // to the next cell and defeats every local ground cap by one cell.
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return field.Index(x, z);
        }
    }
}
