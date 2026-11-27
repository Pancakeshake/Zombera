using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     End lakes: a river that reaches a hollow it may not fill ends in a small lake at the hollow's own
    ///     floor. They do not count toward the eight-lake ceiling and are taken off the exported lake list.
    /// </summary>
    public static partial class LakeBasinPlanner
    {
        /// <summary>The W3 ceiling on generated lakes; end lakes do not count toward it.</summary>
        internal const int MaxGeneratedLakes = 8;

        /// <summary>A lake the walk ends in beside a town keeps this far from every pad core cell.</summary>
        private const float EndLakePadClearanceMeters = 30f;

        /// <summary>An end lake only needs to hold water, not reach the planner's lake-sized floor.</summary>
        private const float EndLakeMinAreaMetersSq = 900f;

        /// <summary>How far above its own floor an end lake may stand.</summary>
        private const float EndLakeRiseMeters = 2f;

        [System.ThreadStatic] private static HashSet<ulong> s_endLakeIds;
        [System.ThreadStatic] private static List<EndLakeStat> s_endLakeStats;
        [System.ThreadStatic] private static int[] s_floodMark;
        [System.ThreadStatic] private static int[] s_floodStack;
        [System.ThreadStatic] private static int s_floodGeneration;

        private struct EndLakeStat
        {
            public ulong Id;
            public float Surface;
            public float Floor;
            public float Area;
        }

        /// <summary>Clears this thread's end-lake book for a new solve.</summary>
        internal static void ResetEndLakes()
        {
            s_endLakeIds = new HashSet<ulong>();
            s_endLakeStats = new List<EndLakeStat>();
        }

        /// <summary>Generated lakes that are not end lakes, the ones the eight-lake ceiling counts.</summary>
        internal static int RegularLakeCount(HydrologyPlan plan)
        {
            if (plan?.Lakes == null)
                return 0;
            if (s_endLakeIds == null || s_endLakeIds.Count == 0)
                return plan.Lakes.Length;
            var end = 0;
            for (var i = 0; i < plan.Lakes.Length; i++)
                if (s_endLakeIds.Contains(plan.Lakes[i].StableId))
                    end++;
            return plan.Lakes.Length - end;
        }

        /// <summary>Removes the end lakes from the exported lake list and records them for the overlay/gate.</summary>
        internal static int DetachEndLakes(HydrologyPlan plan)
        {
            if (plan?.Lakes == null || s_endLakeIds == null || s_endLakeIds.Count == 0)
                return 0;
            var kept = new List<LakeRecord>(plan.Lakes.Length);
            for (var i = 0; i < plan.Lakes.Length; i++)
                if (!s_endLakeIds.Contains(plan.Lakes[i].StableId))
                    kept.Add(plan.Lakes[i]);
            var removed = plan.Lakes.Length - kept.Count;
            if (removed > 0)
                plan.ReplaceWaterFeatures(plan.Rivers, kept.ToArray());
            ExportEndLakes();
            return removed;
        }

        private static void ExportEndLakes()
        {
            var stats = s_endLakeStats;
            if (stats == null || stats.Count == 0)
                return;
            var sb = new StringBuilder(256);
            sb.Append("{\"lakes\":[");
            for (var i = 0; i < stats.Count; i++)
            {
                if (i > 0)
                    sb.Append(',');
                var s = stats[i];
                sb.Append("{\"id\":").Append(s.Id)
                    .Append(",\"surface\":").Append(s.Surface.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(",\"floor\":").Append(s.Floor.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(",\"area\":").Append(s.Area.ToString("F0", CultureInfo.InvariantCulture))
                    .Append('}');
            }

            sb.Append("]}");
            WorldFeatureExport.Write("p3_end_lakes", sb.ToString());
        }

        /// <summary>
        ///     A hollow the river enters that holds a pad core becomes an end lake at its lowest ground outside
        ///     the pads. The surface sits 1 m under the lowest pad core cell and the bed is dug 2 m under it.
        /// </summary>
        internal static bool TryAddEndLake(
            HydrologyPlan plan, LandformField field, HydrologyProfile profile, float[] filled, int cell,
            bool[] padCore, out ulong lakeId, out float area)
        {
            lakeId = 0UL;
            area = 0f;
            if (plan?.WaterClass == null || field == null || profile == null || filled == null)
                return false;
            if (cell < 0 || cell >= filled.Length)
                return false;
            var spill = filled[cell] - FloodToleranceMeters;
            var component = FloodHollow(field, filled, cell, spill, padCore,
                out var minCell, out var minY, out var lowestPad);
            if (component == null || component.Count == 0)
                return false;
            // R26: only a hollow that reaches the ocean is the ocean's; an inland one below sea level (s2's basin) still ends a river.
            for (var i = 0; i < component.Count; i++)
                if (plan.WaterClass[component[i]] is WorldWaterClass.Lake or WorldWaterClass.Ocean)
                    return false;
            // The lake stands at most 2 m above its own floor, and at least 1 m under a pad core.
            var surface = Mathf.Min(spill, minY + EndLakeRiseMeters);
            if (!float.IsPositiveInfinity(lowestPad))
                surface = Mathf.Min(surface, lowestPad - 1f);
            if (surface <= minY + 0.05f)
                return false;
            var clearance = Mathf.CeilToInt(EndLakePadClearanceMeters / field.CellSize);
            var wetStart = FindWetStart(field, component, surface, padCore, clearance);
            if (wetStart < 0)
                return false;
            var wet = FloodEndLake(field, wetStart, surface, padCore, clearance);
            var wetArea = wet.Count * field.CellSize * field.CellSize;
            if (wetArea < EndLakeMinAreaMetersSq)
                return false;

            var basin = new Basin { RepresentativeIndex = minCell };
            for (var i = 0; i < wet.Count; i++)
            {
                var index = wet[i];
                basin.Add(index, index % plan.Width, index / plan.Width,
                    field.WorldHeights[index], filled[index]);
            }

            var ring = TraceRing(plan, field, basin);
            if (ring == null || ring.Length < 4)
                return false;
            if (SignedArea(ring) < 0f)
                System.Array.Reverse(ring);
            var depth = Mathf.Max(0.5f, surface - minY);
            lakeId = EndStableId(GeneratedLakeTag, minCell, surface);
            var lake = new LakeRecord
            {
                StableId = lakeId,
                CenterXZ = Centroid(ring),
                SurfaceWorldY = surface,
                AreaMetersSq = wetArea,
                MaxDepthMeters = depth,
                BoundsXZ = BoundsOf(ring),
                OutlineXZ = ring,
                EstimatedVolumeMetersCubed = wetArea * depth * 0.5f,
                BasinCellCentersXZ = CellCenters(plan, field, ring)
            };
            RiverPolyline outlet = BuildEndLakeOutlet(plan, field, profile, filled, basin, lake, depth);
            if (outlet != null)
            {
                lake.HasOutlet = true;
                lake.OutletXZ = outlet.PointsXZ[0];
                lake.OutletRiverStableId = outlet.StableId;
            }

            lake.ConnectedRiverSystemStableId = lakeId;
            for (var i = 0; i < wet.Count; i++)
            {
                var index = wet[i];
                if (index < 0 || index >= plan.WaterClass.Length)
                    continue;
                plan.WaterClass[index] = WorldWaterClass.Lake;
                plan.SurfaceWorldY[index] = surface;
                plan.DepthMeters[index] = Mathf.Max(0f, surface - field.WorldHeights[index]);
                field.WorldHeights[index] = Mathf.Min(field.WorldHeights[index], surface - 2f);
            }

            var lakes = new List<LakeRecord>((plan.Lakes?.Length ?? 0) + 1);
            if (plan.Lakes != null)
                lakes.AddRange(plan.Lakes);
            lakes.Add(lake);
            var rivers = new List<RiverPolyline>((plan.Rivers?.Length ?? 0) + 1);
            if (plan.Rivers != null)
                rivers.AddRange(plan.Rivers);
            if (outlet != null)
                rivers.Add(outlet);
            plan.ReplaceWaterFeatures(rivers.ToArray(), lakes.ToArray());
            area = wetArea;
            if (s_endLakeIds == null)
                ResetEndLakes();
            s_endLakeIds.Add(lakeId);
            s_endLakeStats.Add(new EndLakeStat
            {
                Id = lakeId, Surface = surface, Floor = minY, Area = wetArea
            });
            return true;
        }

        /// <summary>A distinct id space for end lakes, so a lake and an outlet never repeat a generated id.</summary>
        private static ulong EndStableId(ulong tag, int representative, float surface)
        {
            var hash = 14695981039346656037UL;
            hash = Mix(hash, (uint)representative);
            hash = Mix(hash, (uint)Mathf.RoundToInt(surface * 100f));
            hash = Mix(hash, 0x454E444CU);
            return tag | (hash & 0x0000FFFFFFFFFFFFUL);
        }

        /// <summary>The lowest cell just outside the end lake, found on a mask; a large town hollow is not O(n^2).</summary>
        private static bool TryFindEndOutlet(
            HydrologyPlan plan, Basin basin, float[] filled, out int insideOutlet, out int sill)
        {
            insideOutlet = -1;
            sill = -1;
            var count = plan.WaterClass.Length;
            if (s_floodMark == null || s_floodMark.Length < count)
            {
                s_floodMark = new int[count];
                s_floodStack = new int[count];
                s_floodGeneration = 0;
            }

            var mark = s_floodMark;
            var generation = ++s_floodGeneration;
            for (var i = 0; i < basin.Indices.Count; i++)
                mark[basin.Indices[i]] = generation;
            var best = float.MaxValue;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                var x = index % plan.Width;
                var z = index / plan.Width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= plan.Width || nz >= plan.Height)
                        continue;
                    var ni = nz * plan.Width + nx;
                    if (mark[ni] == generation || plan.WaterClass[ni] == WorldWaterClass.Ocean)
                        continue;
                    if (filled[ni] >= best)
                        continue;
                    best = filled[ni];
                    insideOutlet = index;
                    sill = ni;
                }
            }

            return insideOutlet >= 0 && sill >= 0;
        }

        /// <summary>The hollow's own ground, pad cells included only for the pad floor. A pad is a wall for the
        ///     water, not for the scan; the ground outside the pads is what the end lake may flood.</summary>
        private static List<int> FloodHollow(
            LandformField field, float[] filled, int start, float spill, bool[] padCore,
            out int minCell, out float minY, out float lowestPad)
        {
            minCell = start;
            minY = float.MaxValue;
            lowestPad = float.PositiveInfinity;
            var count = field.Width * field.Height;
            if (s_floodMark == null || s_floodMark.Length < count)
            {
                s_floodMark = new int[count];
                s_floodStack = new int[count];
                s_floodGeneration = 0;
            }

            if (s_floodGeneration == int.MaxValue)
            {
                System.Array.Clear(s_floodMark, 0, s_floodMark.Length);
                s_floodGeneration = 1;
            }

            var generation = ++s_floodGeneration;
            var mark = s_floodMark;
            var stack = s_floodStack;
            var cells = new List<int>(256);
            var top = 0;
            stack[top++] = start;
            mark[start] = generation;
            while (top > 0)
            {
                var index = stack[--top];
                cells.Add(index);
                var height = field.WorldHeights[index];
                var isPad = padCore != null && index < padCore.Length && padCore[index];
                if (!isPad && height < minY)
                {
                    minY = height;
                    minCell = index;
                }

                if (isPad && height < lowestPad)
                    lowestPad = height;
                var x = index % field.Width;
                var z = index / field.Width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                        continue;
                    var next = nz * field.Width + nx;
                    if (mark[next] == generation || field.WorldHeights[next] > spill)
                        continue;
                    mark[next] = generation;
                    stack[top++] = next;
                }
            }

            if (float.IsPositiveInfinity(minY))
                minY = field.WorldHeights[start];
            return cells;
        }

        /// <summary>The lake's own water: cells under the surface, no pad core, and 30 m clear of every pad core.</summary>
        private static List<int> FloodEndLake(
            LandformField field, int start, float surface, bool[] padCore, int clearance)
        {
            var count = field.Width * field.Height;
            if (s_floodMark == null || s_floodMark.Length < count)
            {
                s_floodMark = new int[count];
                s_floodStack = new int[count];
                s_floodGeneration = 0;
            }

            if (s_floodGeneration == int.MaxValue)
            {
                System.Array.Clear(s_floodMark, 0, s_floodMark.Length);
                s_floodGeneration = 1;
            }

            var generation = ++s_floodGeneration;
            var mark = s_floodMark;
            var stack = s_floodStack;
            var cells = new List<int>(256);
            var top = 0;
            stack[top++] = start;
            mark[start] = generation;
            while (top > 0)
            {
                var index = stack[--top];
                if (field.WorldHeights[index] > surface)
                    continue;
                if (!NearPadCore(padCore, field, index, clearance))
                    cells.Add(index);
                var x = index % field.Width;
                var z = index / field.Width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                        continue;
                    var next = nz * field.Width + nx;
                    if (mark[next] == generation || field.WorldHeights[next] > surface)
                        continue;
                    mark[next] = generation;
                    stack[top++] = next;
                }
            }

            return cells;
        }

        private static int FindWetStart(
            LandformField field, List<int> component, float surface, bool[] padCore, int clearance)
        {
            var best = -1;
            var bestHeight = float.MaxValue;
            for (var i = 0; i < component.Count; i++)
            {
                var index = component[i];
                var height = field.WorldHeights[index];
                if (height >= bestHeight || NearPadCore(padCore, field, index, clearance))
                    continue;
                best = index;
                bestHeight = height;
            }

            return best;
        }

        private static bool NearPadCore(bool[] padCore, LandformField field, int index, int clearance)
        {
            if (padCore == null)
                return false;
            var x = index % field.Width;
            var z = index / field.Width;
            for (var dz = -clearance; dz <= clearance; dz++)
            for (var dx = -clearance; dx <= clearance; dx++)
            {
                var nx = x + dx;
                var nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                    continue;
                if (padCore[nz * field.Width + nx])
                    return true;
            }

            return false;
        }

        private static RiverPolyline BuildEndLakeOutlet(
            HydrologyPlan plan, LandformField field, HydrologyProfile profile, float[] filled, Basin basin,
            LakeRecord lake, float depth)
        {
            if (!TryFindEndOutlet(plan, basin, filled, out var insideOutlet, out var sill))
                return null;
            if (!TryRouteOutlet(plan, field, filled, basin, insideOutlet, sill, out var points,
                    out var oceanMouth))
                return null;
            var river = new RiverPolyline
            {
                StableId = EndStableId(GeneratedRiverTag, basin.RepresentativeIndex, lake.SurfaceWorldY),
                RiverSystemStableId = lake.StableId,
                Kind = oceanMouth ? RiverKind.MainStem : RiverKind.Tributary,
                PointsXZ = points,
                WidthMeters = Constant(points.Length, LakeOutletWidthMeters(profile)),
                DepthMeters = Constant(points.Length, 1.5f),
                FlowAccumulation = basin.Cells,
                HasConfluence = !oceanMouth,
                ConfluenceXZ = oceanMouth ? Vector2.zero : points[points.Length - 1],
                HasOceanMouth = oceanMouth,
                OceanMouthXZ = oceanMouth ? points[points.Length - 1] : Vector2.zero,
                SourceLakeStableId = lake.StableId
            };
            for (var i = 0; i < points.Length; i++)
            {
                var x = Mathf.FloorToInt((points[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((points[i].y - field.OriginXZ.y) / field.CellSize);
                if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                    continue;
                var index = z * plan.Width + x;
                if (plan.WaterClass[index] != WorldWaterClass.None)
                    continue;
                plan.WaterClass[index] = WorldWaterClass.River;
                plan.SurfaceWorldY[index] = field.WorldHeights[index];
                plan.DepthMeters[index] = Mathf.Max(0.5f, depth * 0.1f);
            }

            return river;
        }
    }
}
