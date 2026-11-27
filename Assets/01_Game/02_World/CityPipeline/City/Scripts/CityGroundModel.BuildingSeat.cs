// CityGroundModel.BuildingSeat: support nodes move toward the pads that read them, then each pad re-seats on the ground.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private const float SeatMaxFromCarvedMeters = 2f;

        /// <summary>R32 (P15): a pad is re-seated after the support nodes it reads have moved toward it, so the
        /// corners of a footprint read one level instead of the uphill/downhill ground around a median.</summary>
        public static void SeatBuildings(LandformField field, float[] city, LandformField carved, LandformField natural,
            HydrologyPlan water, IReadOnlyList<CityGroundLot> lots, IReadOnlyList<RoadPolyline> roads)
        {
            if (field?.WorldHeights == null || lots == null)
                return;
            var floor = roads == null ? null : StreetBedFloor(field, roads);
            var sums = new float[field.WorldHeights.Length];
            var counts = new int[field.WorldHeights.Length];
            var touched = new List<int>();
            for (var l = 0; l < lots.Count; l++)
                AccumulateSeat(field, water, floor, lots[l], sums, counts, touched);
            WriteSeats(field, city, carved?.WorldHeights, sums, counts, touched);
            var raised = ReseatPads(field, city, natural, water, floor, lots);
            if (roads == null)
                return;
            // R32f2: the street seal that follows cuts raised nodes under a street sample back to its profile
            SealStreetSamples(field, water, roads);
            foreach (var (lot, chosen) in raised)
                DropIfFloating(field, city, water, floor, lot, chosen);
            for (var l = 0; l < lots.Count; l++)
                WallSteepLot(field, natural, city, water, floor, lots[l]);
            for (var l = 0; l < lots.Count; l++)
                SettleFloating(field, city, water, floor, lots[l]);
        }

        // R34e (P15): the seal and drape run after the seat, so a wall is re-measured to the final lowest corner;
        // one over 10 m drops its building
        public static void WallsFollowFinalGround(LandformField field, IReadOnlyList<CityGroundLot> lots, LandformField natural = null,
            float[] city = null)
        {
            foreach (var lot in lots)
            {
                if (!IsLiveLot(lot) || lot.plinthMeters <= 0f)
                    continue;
                CornerHeights(field, lot, out _, out _, out var high);
                if (high - lot.Pad > 3f)
                    LiftSunkPad(field, natural, city, lot, high);
                CornerHeights(field, lot, out _, out var low, out _);
                lot.plinthMeters = Mathf.Max(0f, lot.Pad - low);
                if (lot.plinthMeters > 10f)
                    Drop(lot);
            }
        }

        // R34: a steep lot (corners over 4 m apart) cuts at most 3 m into its high side and stands on a
        // foundation wall (plinthMeters) below that; past 10 m it is not built
        private static void WallSteepLot(LandformField field, LandformField natural, float[] city, HydrologyPlan water, float[] floor, CityGroundLot lot)
        {
            if (!IsLiveLot(lot))
                return;
            lot.plinthMeters = 0f;
            CornerHeights(field, lot, out _, out var low, out var high);
            if (high - low > 10f)
                Drop(lot);
            if (!IsLiveLot(lot) || high - low <= 4f)
                return;
            // flattening under the footprint lifts the bilinear corners a little, so cut again until it holds;
            // never more than OffPadMeters over the ground median (footprintOffPad), nor over natural ground
            // (R34f: earlier fill raised the high side; a pad above all natural ground is fill, padLift)
            var cap = Mathf.Min(Median(UnderSamples(field, Outline(lot))) + OffPadMeters, NaturalCap(natural, Outline(lot)));
            for (var pass = 0; pass < 3 && high - lot.Pad > 2.9f && lot.Pad < cap; pass++)
            {
                lot.Pad = Mathf.Min(high - 2.9f, cap);
                FlattenUnder(field, city, water, floor, lot, Outline(lot));
                CornerHeights(field, lot, out _, out low, out high);
            }
            lot.plinthMeters = Mathf.Max(0f, lot.Pad - low);
        }

        // R32f2: a pad left floating by lowered neighbours or the seal comes down to its highest corner
        private static void SettleFloating(LandformField field, float[] city, HydrologyPlan water, float[] floor, CityGroundLot lot)
        {
            if (!IsLiveLot(lot))
                return;
            CornerHeights(field, lot, out _, out _, out var high);
            if (lot.Pad - high <= FloatingMarginMeters)
                return;
            lot.Pad = high;
            FlattenUnder(field, city, water, floor, lot, Outline(lot));
        }

        // a raised pad that ends floating, or off its ground median (footprintOffPad), keeps the chosen pad;
        // R33: one that ends more than 2 m over its lowest corner comes down to that limit
        private static void DropIfFloating(LandformField field, float[] city, HydrologyPlan water, float[] floor,
            CityGroundLot lot, float chosen)
        {
            CornerHeights(field, lot, out _, out var low, out var high);
            if (lot.Pad - high > FloatingMarginMeters ||
                Mathf.Abs(Median(UnderSamples(field, Outline(lot))) - lot.Pad) > OffPadMeters)
                lot.Pad = chosen;
            else if (lot.Pad - low > AirMeters)
                lot.Pad = Mathf.Max(chosen, low + AirMeters);
            else
                return;
            FlattenUnder(field, city, water, floor, lot, Outline(lot));
        }

        // the air tier (pad over its lowest corner, 2 m) less a margin
        private const float AirMeters = 1.9f;

        private static void AccumulateSeat(LandformField field, HydrologyPlan water, float[] floor,
            CityGroundLot lot, float[] sums, int[] counts, List<int> touched)
        {
            if (!IsLiveLot(lot))
                return;
            SupportBounds(field, lot.Building, out var x0, out var z0, out var x1, out var z1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (KeepsGround(water, floor, index))
                    continue;
                if (counts[index] == 0)
                    touched.Add(index);
                sums[index] += lot.Pad;
                counts[index]++;
            }
        }

        private static void WriteSeats(LandformField field, float[] city, float[] carved, float[] sums, int[] counts, List<int> touched)
        {
            for (var i = 0; i < touched.Count; i++)
            {
                var index = touched[i];
                // The node may not move further than the apron's cut/fill from the ground it started on.
                var ground = field.WorldHeights[index];
                var target = Mathf.Clamp(sums[index] / counts[index],
                    ground - ApronMaxCutMeters, ground + ApronMaxCutMeters);
                // nor further than SeatMaxFromCarvedMeters from the post-carve ground, unless it already was
                if (carved != null)
                    target = Mathf.Clamp(target, Mathf.Min(ground, carved[index] - SeatMaxFromCarvedMeters),
                        Mathf.Max(ground, carved[index] + SeatMaxFromCarvedMeters));
                field.WorldHeights[index] = target;
                if (city != null)
                    city[index] = target;
            }
        }

        // Street beds stay as they are; water cells are not building ground.
        private static bool KeepsGround(HydrologyPlan water, float[] floor, int index) =>
            IsWaterCell(water, index) || floor != null && !float.IsNaN(floor[index]);

        private static List<(CityGroundLot, float)> ReseatPads(LandformField field, float[] city, LandformField natural,
            HydrologyPlan water, float[] floor, IReadOnlyList<CityGroundLot> lots)
        {
            var raised = new List<(CityGroundLot, float)>();
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (!IsLiveLot(lot))
                    continue;
                CornerHeights(field, lot, out var total, out _, out _);
                var outline = Outline(lot);
                var chosen = lot.Pad;
                // R32f: up to the padLift limit over natural ground; with no natural field, never above the chosen pad
                var cap = natural?.WorldHeights == null ? lot.Pad
                    : Mathf.Min(NaturalHigh(natural, lot, outline), UnderSamples(natural, outline).Max()) + PadOverNaturalMeters;
                lot.Pad = Mathf.Min(cap, total / lot.Building.Length);
                FlattenUnder(field, city, water, floor, lot, outline);
                if (cap < chosen)
                    LowerSupport(field, city, water, floor, lot);
                if (lot.Pad <= chosen)
                    continue;
                // R32f2: flattening a raised pad lowers the high inside nodes its corners read; if that leaves it floating, keep the chosen pad
                DropIfFloating(field, city, water, floor, lot, chosen);
                if (lot.Pad > chosen)
                    raised.Add((lot, chosen));
            }
            return raised;
        }

        private const float FloatingMarginMeters = 0.5f;
        // footprintOffPad's limit (4 m) less a margin
        private const float OffPadMeters = 3.9f;
        private const float UnderStepMeters = 3f;

        // as checkcore's under(): the corners plus a 3 m lattice from the grid origin inside the footprint, read bilinear
        private static List<float> UnderSamples(LandformField field, List<Vector2> outline)
        {
            var samples = new List<float>();
            var min = outline[0];
            var max = outline[0];
            foreach (var corner in outline)
            {
                samples.Add(LandformFieldSampling.SampleBilinear(field, corner.x, corner.y));
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }
            var origin = field.OriginXZ;
            for (var i = Mathf.CeilToInt((min.x - origin.x) / UnderStepMeters); i <= Mathf.FloorToInt((max.x - origin.x) / UnderStepMeters); i++)
            for (var j = Mathf.CeilToInt((min.y - origin.y) / UnderStepMeters); j <= Mathf.FloorToInt((max.y - origin.y) / UnderStepMeters); j++)
            {
                var point = origin + new Vector2(i, j) * UnderStepMeters;
                if (Inside(point, outline))
                    samples.Add(LandformFieldSampling.SampleBilinear(field, point.x, point.y));
            }
            return samples;
        }

        private static float Median(List<float> values)
        {
            values.Sort();
            var mid = values.Count / 2;
            return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) * 0.5f;
        }

        private static void CornerHeights(LandformField field, CityGroundLot lot, out float total, out float low, out float high)
        {
            total = 0f;
            low = float.MaxValue;
            high = float.MinValue;
            foreach (var corner in lot.Building)
            {
                var height = LandformFieldSampling.SampleBilinear(field, corner[0], corner[1]);
                total += height;
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
            }
        }

        // padLift's limit (1.5 m) less a margin
        private const float PadOverNaturalMeters = 1.4f;

        // R35: lift a sunk pad under its caps + the viewer's padLift (cell centres) unless already over it; flatten only the city field
        private static void LiftSunkPad(LandformField field, LandformField natural, float[] city, CityGroundLot lot, float high)
        {
            var viewer = natural?.WorldHeights == null ? float.MaxValue : PadOverNaturalMeters
                + CentresInside(natural, lot).Select(i => natural.WorldHeights[i]).DefaultIfEmpty(float.MaxValue).Max();
            var pad = Mathf.Min(high - 2.9f, lot.Pad > viewer ? float.MaxValue : viewer, NaturalCap(natural, Outline(lot)),
                Median(UnderSamples(field, Outline(lot))) + OffPadMeters);
            if (pad <= lot.Pad)
                return;
            lot.Pad = pad;
            foreach (var index in city == null ? Enumerable.Empty<int>() : CentresInside(field, lot))
                city[index] = pad;
        }

        private static IEnumerable<int> CentresInside(LandformField field, CityGroundLot lot)
        {
            var outline = Outline(lot);
            SupportBounds(field, lot.Building, out var x0, out var z0, out var x1, out var z1);
            for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                    if (Inside(field.CellCenterXZ(x, z), outline, 1e-4f))
                        yield return field.Index(x, z);
        }

        // R34f: padLift's limit as checkcore reads it (the under() lattice max); no natural field, no limit
        private static float NaturalCap(LandformField natural, List<Vector2> outline) =>
            natural?.WorldHeights == null ? float.MaxValue : UnderSamples(natural, outline).Max() + PadOverNaturalMeters;

        private static List<Vector2> Outline(CityGroundLot lot)
        {
            var outline = new List<Vector2>(lot.Building.Length);
            foreach (var corner in lot.Building)
                outline.Add(new Vector2(corner[0], corner[1]));
            return outline;
        }

        // as padLift reads it: the highest natural cell centre inside the footprint, else the highest corner
        private static float NaturalHigh(LandformField natural, CityGroundLot lot, List<Vector2> outline)
        {
            var high = float.MinValue;
            SupportBounds(natural, lot.Building, out var x0, out var z0, out var x1, out var z1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (Inside(natural.CellCenterXZ(x, z), outline))
                    high = Mathf.Max(high, natural.WorldHeights[natural.Index(x, z)]);
            if (high > float.MinValue)
                return high;
            foreach (var corner in lot.Building)
                high = Mathf.Max(high, LandformFieldSampling.SampleBilinear(natural, corner[0], corner[1]));
            return high;
        }

        // the stamp's flat pad: every cell centre inside the footprint ends on the pad
        private static void FlattenUnder(LandformField field, float[] city, HydrologyPlan water, float[] floor,
            CityGroundLot lot, List<Vector2> outline)
        {
            SupportBounds(field, lot.Building, out var x0, out var z0, out var x1, out var z1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (!Inside(field.CellCenterXZ(x, z), outline, 1e-4f))
                    continue;
                // the city (post-pads) field is the stamp's flat pad everywhere; the final field keeps its beds
                if (city != null)
                    city[index] = lot.Pad;
                if (!KeepsGround(water, floor, index))
                    field.WorldHeights[index] = lot.Pad;
            }
        }

        // R32f2: a pad the natural cap lowered takes its fill down with it, or the footprint sits in it (footprintOffPad)
        private static void LowerSupport(LandformField field, float[] city, HydrologyPlan water, float[] floor, CityGroundLot lot)
        {
            SupportBounds(field, lot.Building, out var x0, out var z0, out var x1, out var z1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (KeepsGround(water, floor, index))
                    continue;
                field.WorldHeights[index] = Mathf.Min(field.WorldHeights[index], lot.Pad);
                if (city != null)
                    city[index] = Mathf.Min(city[index], lot.Pad);
            }
        }

        private static bool IsLiveLot(CityGroundLot lot) =>
            lot != null && lot.Building != null && lot.Building.Length >= 3 && lot.Pad > -1e8f;

        private static void SupportBounds(LandformField field, float[][] building,
            out int x0, out int z0, out int x1, out int z1)
        {
            var minX = building[0][0];
            var maxX = minX;
            var minZ = building[0][1];
            var maxZ = minZ;
            for (var i = 1; i < building.Length; i++)
            {
                minX = Mathf.Min(minX, building[i][0]);
                maxX = Mathf.Max(maxX, building[i][0]);
                minZ = Mathf.Min(minZ, building[i][1]);
                maxZ = Mathf.Max(maxZ, building[i][1]);
            }

            // A corner reads the grid nodes around it, not only the cells whose centres fall inside.
            var cell = field.CellSize;
            x0 = Mathf.Clamp(Mathf.FloorToInt((minX - field.OriginXZ.x) / cell - 0.5f), 0, field.Width - 1);
            z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - field.OriginXZ.y) / cell - 0.5f), 0, field.Height - 1);
            x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - field.OriginXZ.x) / cell - 0.5f), x0, field.Width - 1);
            z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - field.OriginXZ.y) / cell - 0.5f), z0, field.Height - 1);
        }
    }
}
