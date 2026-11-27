using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     A hollow the drainage walk crossed becomes a lake with the planner's own record and outlet: the fill
    ///     already fixed the spill level and the sill, so <see cref="PlanOneBasin" /> owns the surface, the ring and
    ///     the outlet river. The candidate is rejected only for the planner's area ceiling or a pad core under it.
    /// </summary>
    public static partial class LakeBasinPlanner
    {
        /// <summary>Why a crossed hollow did or did not become a lake; the walk fills or drops by this.</summary>
        internal enum HollowLakeReason
        {
            Added,
            TooSmall,
            OverArea,
            PadCore,
            AtLimit,
            Other
        }

        internal static bool TryAddHollowLake(
            HydrologyPlan plan, LandformField field, HydrologyProfile profile, float[] filled,
            int cell, bool[] padCore, out ulong lakeId, out RiverPolyline outlet,
            out HollowLakeReason reason, out float area, out float depth)
        {
            lakeId = 0UL;
            outlet = null;
            reason = HollowLakeReason.Other;
            area = 0f;
            depth = 0f;
            if (plan?.WaterClass == null || field == null || profile == null || filled == null)
                return false;
            var basin = ScanHollow(field, filled, cell, padCore);
            if (basin == null)
                return false;
            area = basin.Cells * field.CellSize * field.CellSize;
            if (area < MinLakeAreaMetersSq)
            {
                reason = HollowLakeReason.TooSmall;
                return false;
            }

            for (var i = 0; i < basin.Indices.Count; i++)
                if (padCore != null && basin.Indices[i] < padCore.Length && padCore[basin.Indices[i]])
                {
                    reason = HollowLakeReason.PadCore;
                    return false;
                }

            depth = basin.SpillWorldY - basin.MinWorldY;
            // shortcut: hollow lakes stop at 8 generated, the W3 ceiling; end lakes are not counted.
            if (RegularLakeCount(plan) >= 8)
            {
                reason = HollowLakeReason.AtLimit;
                return false;
            }

            if (area > MaxLakeAreaMetersSq)
            {
                reason = HollowLakeReason.OverArea;
                return false;
            }

            if (depth < MinLakeDepthMeters || depth > MaxLakeDepthMeters || basin.MinWorldY < 0.5f)
                return false;
            var margin = EdgeMarginCells;
            if (basin.MinX <= margin || basin.MinZ <= margin ||
                basin.MaxX >= plan.Width - 1 - margin || basin.MaxZ >= plan.Height - 1 - margin)
                return false;

            var lakes = new List<LakeRecord>((plan.Lakes?.Length ?? 0) + 1);
            if (plan.Lakes != null)
                lakes.AddRange(plan.Lakes);
            var rivers = new List<RiverPolyline>((plan.Rivers?.Length ?? 0) + 1);
            if (plan.Rivers != null)
                rivers.AddRange(plan.Rivers);
            if (!PlanOneBasin(plan, field, profile, basin, filled, lakes, rivers, padCore))
                return false;

            plan.ReplaceWaterFeatures(rivers.ToArray(), lakes.ToArray());
            lakeId = lakes[lakes.Count - 1].StableId;
            outlet = rivers[rivers.Count - 1];
            reason = HollowLakeReason.Added;
            return true;
        }

        /// <summary>
        ///     R115: a hollow too small for a lake, or a lake-sized one past the 8-lake ceiling, is filled to
        ///     the pour-fill height the ground already holds, so the river crosses it with its normal bed
        ///     instead of ending there. Returns false when the basin touches a pad core (already blocked).
        /// </summary>
        internal static bool FillHollow(
            LandformField field, float[] filled, int cell, bool[] padCore, WorldWaterClass[] water,
            bool[] riverCells, out float area, out float deepestFill) =>
            FillHollowCore(field, filled, cell, padCore, water, riverCells, float.PositiveInfinity,
                out area, out deepestFill);

        /// <summary>R119: fills a hollow only while its deepest raise stays under <paramref name="maxFillMeters" />.</summary>
        internal static bool TryFillShallowHollow(
            LandformField field, float[] filled, int cell, bool[] padCore, WorldWaterClass[] water,
            bool[] riverCells, float maxFillMeters, out float area, out float deepestFill) =>
            FillHollowCore(field, filled, cell, padCore, water, riverCells, maxFillMeters,
                out area, out deepestFill);

        private static bool FillHollowCore(
            LandformField field, float[] filled, int cell, bool[] padCore, WorldWaterClass[] water,
            bool[] riverCells, float maxFillMeters, out float area, out float deepestFill)
        {
            area = 0f;
            deepestFill = 0f;
            var basin = ScanHollow(field, filled, cell, padCore);
            if (basin == null)
                return false;
            // The basin's deepest raise is known before any cell moves, so a hollow that is too deep is
            // refused whole: no half-filled rim and no plateau in a valley.
            var deepest = 0f;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                if (padCore != null && index < padCore.Length && padCore[index])
                    continue;
                if (water != null && index < water.Length && water[index] != WorldWaterClass.None)
                    continue;
                if (riverCells != null && index < riverCells.Length && riverCells[index])
                    continue;
                var raise = filled[index] - field.WorldHeights[index];
                if (raise > deepest)
                    deepest = raise;
            }

            if (deepest > maxFillMeters)
                return false;
            var filledCells = 0;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                // A pad core or an existing water body already owns its ground: never raise it.
                if (padCore != null && index < padCore.Length && padCore[index])
                    continue;
                if (water != null && index < water.Length && water[index] != WorldWaterClass.None)
                    continue;
                if (riverCells != null && index < riverCells.Length && riverCells[index])
                    continue;
                var raise = filled[index] - field.WorldHeights[index];
                if (raise > deepestFill)
                    deepestFill = raise;
                field.WorldHeights[index] = filled[index];
                filledCells++;
            }

            if (filledCells == 0)
                return false;
            area = basin.Cells * field.CellSize * field.CellSize;
            return true;
        }

        /// <summary>Rewrites the lake export so the overlay and the gate see the lakes the hollows added.</summary>
        internal static void PublishLakes(HydrologyPlan plan) => ExportFeature(plan, 0);

        // A scan runs for every hollow a walk meets; reusing the mark/stack keeps its cost to the basin,
        // not a 640k allocation per call. Thread-static because the tests solve in parallel.
        [System.ThreadStatic] private static int[] s_scanMark;
        [System.ThreadStatic] private static int[] s_scanStack;
        [System.ThreadStatic] private static int s_scanGeneration;

        /// <summary>The flooded component that holds the crossed cell: the hollow the pour fill raised.</summary>
        private static Basin ScanHollow(LandformField field, float[] filled, int start, bool[] padCore)
        {
            var count = field.Width * field.Height;
            if (start < 0 || start >= count)
                return null;
            if (padCore != null && start < padCore.Length && padCore[start])
                return null;
            if (s_scanMark == null || s_scanMark.Length < count)
            {
                s_scanMark = new int[count];
                s_scanStack = new int[count];
                s_scanGeneration = 0;
            }

            if (s_scanGeneration == int.MaxValue)
            {
                System.Array.Clear(s_scanMark, 0, s_scanMark.Length);
                s_scanGeneration = 1;
            }

            var generation = ++s_scanGeneration;
            var mark = s_scanMark;
            var stack = s_scanStack;
            var basin = new Basin { RepresentativeIndex = start };
            // The basin stops at the spill level the fill gives the crossed cell. Comparing against the
            // fill depth instead flooded every depression chained to the same outlet, which made a small
            // pit read as a map-wide basin and hid it from the small-pit fill. A pad core is a wall, as
            // the walk treats it, so a hollow beside a town is not refused as a pad-wide basin.
            var spill = filled[start] - FloodToleranceMeters;
            var top = 0;
            stack[top++] = start;
            mark[start] = generation;
            while (top > 0)
            {
                var index = stack[--top];
                var x = index % field.Width;
                var z = index / field.Width;
                basin.Add(index, x, z, field.WorldHeights[index], filled[index]);
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                        continue;
                    var ni = nz * field.Width + nx;
                    if (mark[ni] == generation || field.WorldHeights[ni] > spill ||
                        (padCore != null && ni < padCore.Length && padCore[ni]))
                        continue;
                    mark[ni] = generation;
                    stack[top++] = ni;
                }
            }

            return basin;
        }
    }
}
