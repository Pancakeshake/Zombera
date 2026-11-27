// TrafficTargetPolicy.cs
// Scope: the traffic DesiredCount the population host hands to TrafficSystem. Pure C# on purpose: popsim2d and the
// EditMode tests link this file unchanged. The target is people-driven (living records near the focus), not the old
// Gaussian density SHAPE, because that shape reads ~0 at a residential edge and in a small town even though people
// live there.

using System;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Traffic target from living people near the player. Traffic clamps the value to
    ///     [0, maxCars] on its side (a non-null target is not thinned by outbreak progress), so this policy applies
    ///     <c>(1 - progress)</c> itself and never exceeds the caller's cap.
    /// </summary>
    public static class TrafficTargetPolicy
    {
        /// <summary>
        ///     Used only until TrafficSystem.MaxActiveCars is in main; then the materializer passes the live cap.
        /// </summary>
        public const int DefaultMaxCars = 40;

        /// <summary>
        ///     Residents at which a settlement is "full size": its target is not scaled down. A town (>= 130
        ///     residents) or a city therefore resolves exactly as it did before the scale-to-size change.
        /// </summary>
        public const int FullSizeResidents = 130;

        /// <summary>
        ///     Living people per daytime car in the people-driven part of the target. Measured on the popsim2d seed
        ///     sweep (seeds 1, 2, 3, 7, 42, 13-site fixture, 160 m radius) BEFORE the size factor was introduced, so
        ///     these are full-size/town-edge and centre numbers; the scaled table is on
        ///     <see cref="ResolveTrafficTarget(int,float,float,int,int)" />:
        ///     <code>
        ///     focus        living       day        night
        ///     edge         6-65         10-11      3
        ///     city centre  234-311      40 (cap)   -
        ///     small town   34-142       10-24      3-6
        ///     </code>
        ///     5.9 keeps even the lowest city-centre count (234, seed 7 City_2) at the 40-car cap: 234 / 5.9 = 39.7,
        ///     which rounds to 40. 6.0 people per car would resolve that one centre at 39.
        /// </summary>
        public const float PeoplePerCar = 5.9f;

        /// <summary>
        ///     Minimum target in the 08:00-18:00 window. The agreed edge-of-town daytime target is 10-12 cars and a
        ///     small town must be at least 3, so the floor is 10 and the people term supplies the rest up to 12.
        /// </summary>
        public const int DayFloor = 10;

        /// <summary>
        ///     Minimum target in the 22:00-05:00 window: 30% of the day floor, the user's night-traffic decision. The
        ///     people term at an edge reaches at most ~2.8 by 02:00 (~3.9 from 22:00 to midnight), so the edge target
        ///     at 02:00 is this floor.
        /// </summary>
        public const int NightFloor = 3;

        /// <summary>
        ///     How much of the full-size target a settlement earns: <c>clamp01(settlementResidents /
        ///     <see cref="FullSizeResidents" />)</c>. A 45-resident village is 0.346, a 96-resident small town 0.738,
        ///     and a settlement of <see cref="FullSizeResidents" /> or more is 1 (unchanged).
        /// </summary>
        public static float SizeFactor(int settlementResidents)
        {
            if (settlementResidents <= 0) return 0f;
            var factor = settlementResidents / (float)FullSizeResidents;
            return factor > 1f ? 1f : factor;
        }

        /// <summary>
        ///     Resolves the desired car count, scaled to the settlement's size ("scale to size"): a 45-person village
        ///     street shows a few cars instead of the 10 a full-size town edge gets.
        ///     <paramref name="livingNearby" /> is Alive + Sheltering + Infected within 160 m; <paramref name="hour" />
        ///     is 0..24 (NaN means daytime); progress is clamped to 0..1 and scales the clamped target, so a collapsed
        ///     outbreak is exactly 0. <paramref name="maxCars" /> is the live Traffic cap (a negative value clamps to 0).
        ///     <paramref name="settlementResidents" /> is the RESIDENT count of the settlement (records flagged
        ///     Resident, not PersonCount including daytime occupants).
        ///     <para>
        ///         Result = round(clamp(SizeFactor x max(floor(hour), livingNearby / PeoplePerCar x
        ///         TimeOfDayFactor(hour)), 0, maxCars) x (1 - progress)). A settlement smaller than full size with at
        ///         least one resident and progress below 1 gets at least one car during the day.
        ///     </para>
        ///     <para>
        ///         Measured on the popsim2d seed sweep (seeds 1, 2, 3, 7, 42, 13-site fixture, 160 m radius; day is
        ///         12:00, night is 02:00):
        ///     </para>
        ///     <code>
        ///     focus                     residents  day       night
        ///     village edge/centre       34-58      1-4       1
        ///     small-town edge           59-129     3-9       1-3
        ///     small-town centre (96)   96         12        3
        ///     town/city edge            >= 130     10-12     3
        ///     town centre               130-999    19-24     5-6
        ///     city centre               >= 1000    40 (cap)  10-13
        ///     </code>
        /// </summary>
        public static int ResolveTrafficTarget(int livingNearby, float hour, float outbreakProgress, int maxCars,
            int settlementResidents)
        {
            if (maxCars < 0) maxCars = 0;
            if (livingNearby < 0) livingNearby = 0;
            var people = livingNearby / PeoplePerCar * DensityField.TimeOfDayFactor(hour);
            var target = SizeFactor(settlementResidents) * Math.Max(FloorForHour(hour), people);
            if (float.IsNaN(target) || target < 0f) target = 0f;
            if (target > maxCars) target = maxCars;
            var scaled = (int)Math.Round(target * (1f - Clamp01(outbreakProgress)));
            return ApplySmallSettlementMinimum(scaled, settlementResidents, hour, outbreakProgress, maxCars);
        }

        /// <summary>
        ///     The pre-scale-to-size signature, kept for callers that have no settlement (Traffic's own seam tests and
        ///     the logging paths). It delegates with <paramref name="settlementResidents" /> =
        ///     <see cref="FullSizeResidents" />, so the factor is 1 and the result is today's behaviour.
        /// </summary>
        public static int ResolveTrafficTarget(int livingNearby, float hour, float outbreakProgress, int maxCars)
        {
            return ResolveTrafficTarget(livingNearby, hour, outbreakProgress, maxCars, FullSizeResidents);
        }

        /// <summary>
        ///     The same target with the host's null rules: <c>null</c> means "leave Traffic's own default" and is
        ///     returned when the store/field is not ready or the focus is outside every city's padded rectangle.
        ///     Never 0-by-accident outside a city.
        /// </summary>
        public static int? Resolve(int livingNearby, float hour, float outbreakProgress, int maxCars, bool storeReady,
            bool insideCity, int settlementResidents)
        {
            if (!storeReady || !insideCity) return null;
            return ResolveTrafficTarget(livingNearby, hour, outbreakProgress, maxCars, settlementResidents);
        }

        /// <summary>
        ///     The pre-scale-to-size null overload, delegating at full size (factor 1, today's behaviour).
        /// </summary>
        public static int? Resolve(int livingNearby, float hour, float outbreakProgress, int maxCars, bool storeReady,
            bool insideCity)
        {
            return Resolve(livingNearby, hour, outbreakProgress, maxCars, storeReady, insideCity, FullSizeResidents);
        }

        /// <summary>
        ///     Minimum cars for an hour: <see cref="DayFloor" /> from 08:00 to 18:00, <see cref="NightFloor" />
        ///     from 22:00 to 05:00, linear in the two shoulder windows. NaN is treated as daytime, matching
        ///     <see cref="DensityField.TimeOfDayFactor" />.
        /// </summary>
        public static float FloorForHour(float hour)
        {
            if (float.IsNaN(hour)) return DayFloor;
            var h = hour;
            if (h < 0f) h = 0f;
            if (h >= 24f) h -= 24f * (float)Math.Floor(h / 24f);

            if (h < 5f) return NightFloor;
            if (h < 8f) return NightFloor + (h - 5f) / 3f * (DayFloor - NightFloor);
            if (h < 18f) return DayFloor;
            if (h < 22f) return DayFloor - (h - 18f) / 4f * (DayFloor - NightFloor);
            return NightFloor;
        }

        /// <summary>
        ///     Alive + Sheltering + Infected within <paramref name="radiusMeters" /> of the focus, walked through
        ///     the store's per-cell index (never the whole store) and tested against each record's real position.
        ///     Allocation-free. Returns 0 when the store, field or cell index is not ready.
        /// </summary>
        public static int CountLivingInRadius(PopulationStore store, float x, float z, float radiusMeters)
        {
            var field = store?.Field;
            if (field == null || store.PeopleByCell == null || store.PeopleByCell.Length < field.CellCount) return 0;
            if (!(radiusMeters > 0f)) return 0;

            var cellSize = field.CellSizeMeters;
            if (!(cellSize > 0f)) return 0;
            var radiusSquared = radiusMeters * radiusMeters;
            // One extra cell on each axis: a record is jittered inside its cell, so its position can be within the
            // radius while the cell centre that indexes it lies just outside. The per-record distance test below
            // keeps the extra cells from over-counting.
            var reach = radiusMeters + cellSize;
            var minColumn = ColumnAt(field, x - reach);
            var maxColumn = ColumnAt(field, x + reach);
            var minRow = RowAt(field, z - reach);
            var maxRow = RowAt(field, z + reach);
            var count = 0;
            for (var row = minRow; row <= maxRow; row++)
            {
                var baseIndex = row * field.Columns;
                for (var column = minColumn; column <= maxColumn; column++)
                    count += CountLivingInCell(store, store.PeopleByCell[baseIndex + column], x, z, radiusSquared);
            }

            return count;
        }

        private static int CountLivingInCell(PopulationStore store, int[] people, float x, float z, float radiusSquared)
        {
            var count = 0;
            for (var i = 0; i < people.Length; i++)
            {
                var person = people[i];
                if (!IsLiving(store.State[person])) continue;
                var dx = store.X[person] - x;
                var dz = store.Z[person] - z;
                if (dx * dx + dz * dz <= radiusSquared) count++;
            }

            return count;
        }

        /// <summary>Alive, Sheltering or Infected: people still about. Dead, Fled, Collapsed and Turned are not.</summary>
        public static bool IsLiving(int state)
        {
            return state == (int)PersonState.Alive || state == (int)PersonState.Sheltering
                   || state == (int)PersonState.Infected;
        }

        /// <summary>
        ///     A small settlement must still show a car by day: rounded scaling can take a 1- or 2-resident settlement
        ///     to 0. Only applies in the daytime window, never against a caller cap of 0, never once the outbreak has
        ///     fully progressed, and never at full size - a town or city keeps the pre-scale-to-size result exactly,
        ///     including a near-collapsed progress scaling it to 0.
        /// </summary>
        private static int ApplySmallSettlementMinimum(int scaled, int settlementResidents, float hour,
            float outbreakProgress, int maxCars)
        {
            if (scaled != 0 || settlementResidents < 1 || settlementResidents >= FullSizeResidents) return scaled;
            if (maxCars < 1 || FloorForHour(hour) < DayFloor) return scaled;
            return Clamp01(outbreakProgress) < 1f ? 1 : scaled;
        }

        private static int ColumnAt(in DensityField field, float x)
        {
            var column = (int)Math.Floor((x - field.MinX) / field.CellSizeMeters);
            if (column < 0) return 0;
            if (column >= field.Columns) return field.Columns - 1;
            return column;
        }

        private static int RowAt(in DensityField field, float z)
        {
            var row = (int)Math.Floor((z - field.MinZ) / field.CellSizeMeters);
            if (row < 0) return 0;
            if (row >= field.Rows) return field.Rows - 1;
            return row;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }
    }
}
