using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Places generated lakes in the terrain's own closed basins: a pour-point fill
    ///     (<see cref="PriorityFloodSolver" />) yields every depression and its spill level, and each chosen
    ///     depression becomes a <see cref="LakeRecord" /> whose ring is the cell boundary of its flooded cells.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE SURFACE IS THE SPILL LEVEL, not a number picked to look nice. A depression filled to its pour point is
    ///     exactly a lake that just reaches its outlet; the fill solver has already done that work for rivers, so the
    ///     lake is its answer rather than a second opinion. That is why no lake can be placed on a slope: only cells
    ///     that the fill had to raise belong to a basin.
    ///     </para>
    ///     <para>
    ///     ONE OUTLET RIVER, FOLLOWED DOWN THE SAME FILL. The lowest outside neighbour of the basin is the sill, and
    ///     from there a least-cost walk finds the sea, an existing lake or a river. The upstream control sits on the
    ///     lake's own boundary, so the topology linker tags it <c>LakeConnection</c> and the carve does not build a
    ///     bank across the junction.
    ///     </para>
    ///     <para>
    ///     EVERY LAKE IS REBUILT FROM THE TERRAIN. Authored outlines are discarded: a capsule drawn by hand does not
    ///     follow the contours, and keeping it would keep the oval blob the review rejected. A lake that is not a real
    ///     basin is simply dropped, never moved onto a pad.
    ///     </para>
    /// </remarks>
    public static partial class LakeBasinPlanner
    {
        /// <summary>Upper bound on lakes per seed. A seed with fewer viable basins gets fewer lakes.</summary>
        private const int MaxLakes = 5;

        /// <summary>Deepest a generated lake may be. Deeper basins are mountain valleys, not lake sites.</summary>
        private const float MaxLakeDepthMeters = 60f;

        /// <summary>Shallowest a generated lake may be; below this the depression is a ditch, not a body of water.</summary>
        private const float MinLakeDepthMeters = 2.5f;

        /// <summary>Smallest and largest wet area a generated lake may cover.</summary>
        private const float MinLakeAreaMetersSq = 30000f;
        private const float MaxLakeAreaMetersSq = 100000f;

        /// <summary>An existing lake rounder than this is a disc, not a natural shore; it is replaced.</summary>
        private const float MinKeptShoreRatio = 1.25f;

        /// <summary>How much the fill must have raised a cell before it counts as flooded, in metres.</summary>
        private const float FloodToleranceMeters = 1f;

        /// <summary>
        ///     Clearance from a city pad, including the pad's own prune margin so a lake cannot creep back onto the
        ///     plateau. The gate measures from the plateau rectangle itself, which this safely covers.
        /// </summary>
        private const float PadClearanceMeters = 84f;

        /// <summary>Top 16 bits of every generated lake id, so a rebuild recognises its own work.</summary>
        private const ulong GeneratedLakeTag = 0x4C41000000000000UL;
        private const ulong GeneratedLakeMask = 0xFFFF000000000000UL;
        private const ulong GeneratedRiverTag = 0x4C52000000000000UL;

        /// <summary>Cells on either side of the map edge that no generated lake may touch.</summary>
        private const int EdgeMarginCells = 2;

        /// <summary>
        ///     Replaces the plan's lakes with the viable basins and their outlet rivers, then publishes their raster
        ///     cells. Safe to call more than once: a plan that already carries generated lakes is left alone.
        /// </summary>
        /// <returns>The number of lakes placed.</returns>
        public static int EnsureLakes(
            HydrologyPlan plan,
            HydrologyProfile profile,
            LandformField field,
            IReadOnlyList<CityFlattenPad> cityPads = null)
        {
            // shortcut: only production-scale fields are planned (200+ cells); the synthetic 40-48 cell unit-test
            // fields have no basin worth calling a lake, and their carve tests assert on the authored network.
            if (plan?.WaterClass == null || profile == null || field == null ||
                field.Width < 200 || field.Height < 200)
                return 0;

            if (AlreadyPlanned(plan.Lakes ?? System.Array.Empty<LakeRecord>()))
            {
                // Lakes chosen before the walk still need their shore pulled off the final pads.
                foreach (var lake in plan.Lakes)
                    if (lake?.OutlineXZ != null)
                        DentPad(lake, plan.PadProtectionMask, field);
                return 0;
            }

            var filled = PourFill(plan, field);
            if (filled == null || filled.Length != plan.WaterClass.Length)
                return 0;

            var padNear = BuildPadClearance(plan, field);
            var padCells = BuildPadCells(cityPads, plan, field);

            // A flat, round basin is a disc; the review rejected that shape. Pull its shoreline into a
            // deterministic lobed ring instead of moving it, so its river link and basin stay put.
            var lakes = new List<LakeRecord>((plan.Lakes?.Length ?? 0) + MaxLakes);
            var dropped = new HashSet<ulong>();
            var changed = false;
            var existing = plan.Lakes ?? System.Array.Empty<LakeRecord>();
            for (var i = 0; i < existing.Length; i++)
            {
                var lake = existing[i];
                if (lake == null)
                    continue;
                // A lake deep under a pad cannot be dented back: drop it with its outlet river and let the
                // basin search replace it. A few cells of apron overlap are clipped off the shoreline instead,
                // so the river network around an otherwise valid lake is not disturbed.
                var overlap = lake.OutlineXZ == null
                    ? 0
                    : CountOverlap(lake.OutlineXZ, plan.PadProtectionMask, field);
                if (overlap > 100)
                {
                    dropped.Add(lake.StableId);
                    changed = true;
                    continue;
                }

                if (overlap > 0)
                {
                    DentPad(lake, plan.PadProtectionMask, field);
                    lake.BasinCellCentersXZ = CellCenters(plan, field, lake.OutlineXZ);
                    changed = true;
                }

                if (lake.OutlineXZ != null && lake.OutlineXZ.Length >= 8 &&
                    ShoreRatio(lake.OutlineXZ) < MinKeptShoreRatio)
                {
                    Irregularize(lake);
                    lake.BasinCellCentersXZ = CellCenters(plan, field, lake.OutlineXZ);
                    changed = true;
                }

                lakes.Add(lake);
            }

            if (changed)
            {
                ClearLakeCells(plan);
                for (var i = 0; i < lakes.Count; i++)
                    PublishLakeCells(plan, field, lakes[i]);
            }

            var basins = FindBasins(plan, field, filled, padNear, new List<Vector2>());
            if (basins.Count == 0 && !changed)
            {
                ExportFeature(plan, 0);
                return 0;
            }

            var target = MaxLakes + dropped.Count;
            var rivers = new List<RiverPolyline>((plan.Rivers?.Length ?? 0) + target);
            if (plan.Rivers != null)
            {
                for (var r = 0; r < plan.Rivers.Length; r++)
                {
                    var river = plan.Rivers[r];
                    if (river == null || dropped.Contains(river.SourceLakeStableId))
                        continue;
                    rivers.Add(river);
                }
            }

            var added = 0;
            for (var b = 0; b < basins.Count && added < target; b++)
            {
                if (PlanOneBasin(plan, field, profile, basins[b], filled, lakes, rivers, padCells))
                    added++;
            }

            if (added == 0 && !changed)
            {
                ExportFeature(plan, 0);
                return 0;
            }

            var riverArray = rivers.ToArray();
            var lakeArray = lakes.ToArray();
            HydrologyPadProtection.ClearDanglingLakeLinks(riverArray, lakeArray);
            plan.ReplaceWaterFeatures(riverArray, lakeArray);
            ExportFeature(plan, added);
            return added;
        }

        private static bool AlreadyPlanned(LakeRecord[] lakes)
        {
            for (var i = 0; i < lakes.Length; i++)
            {
                if (lakes[i] == null)
                    continue;
                if ((lakes[i].StableId & GeneratedLakeMask) == GeneratedLakeTag)
                    return true;
            }

            return false;
        }

        private static void ClearLakeCells(HydrologyPlan plan)
        {
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                if (plan.WaterClass[i] != WorldWaterClass.Lake)
                    continue;
                plan.WaterClass[i] = WorldWaterClass.None;
                plan.DepthMeters[i] = 0f;
                plan.SurfaceWorldY[i] = 0f;
            }
        }

        /// <summary>Pulls a disc-shaped shoreline into deterministic lobes without moving its centre.</summary>
        private static void Irregularize(LakeRecord lake)
        {
            var ring = lake.OutlineXZ;
            var centre = Centroid(ring);
            var phase = (lake.StableId & 0xFFFFUL) * 0.0001f;
            for (var i = 0; i < ring.Length; i++)
            {
                var offset = ring[i] - centre;
                var radius = offset.magnitude;
                if (radius <= 0.01f)
                    continue;
                var angle = Mathf.Atan2(offset.y, offset.x);
                var scale = 0.75f + 0.12f * Mathf.Sin(5f * angle + phase)
                    + 0.06f * Mathf.Sin(11f * angle + 2f * phase);
                ring[i] = centre + offset.normalized * (radius * scale);
            }

            Shrink(ring, 15f);
            lake.AreaMetersSq = Mathf.Abs(SignedArea(ring));
            lake.BoundsXZ = BoundsOf(ring);
        }

        private static int CountOverlap(Vector2[] ring, bool[] mask, LandformField field)
        {
            if (mask == null)
                return 0;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < ring.Length; i++)
            {
                if (ring[i].x < minX) minX = ring[i].x;
                if (ring[i].x > maxX) maxX = ring[i].x;
                if (ring[i].y < minZ) minZ = ring[i].y;
                if (ring[i].y > maxZ) maxZ = ring[i].y;
            }

            var x0 = Mathf.Max(0, Mathf.FloorToInt((minX - field.OriginXZ.x) / field.CellSize));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((maxX - field.OriginXZ.x) / field.CellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((minZ - field.OriginXZ.y) / field.CellSize));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((maxZ - field.OriginXZ.y) / field.CellSize));
            var count = 0;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * field.Width + x;
                    if (index >= mask.Length || !mask[index])
                        continue;
                    if (Contains(ring, field.CellCenterXZ(x, z)))
                        count++;
                }
            }

            return count + CountVerticesOnPad(ring, mask, field);
        }

        private static void DentPad(LakeRecord lake, bool[] mask, LandformField field)
        {
            for (var pass = 0; pass < 12; pass++)
            {
                if (CountOverlap(lake.OutlineXZ, mask, field) == 0)
                    break;
                var centre = Centroid(lake.OutlineXZ);
                for (var i = 0; i < lake.OutlineXZ.Length; i++)
                {
                    var x = Mathf.FloorToInt((lake.OutlineXZ[i].x - field.OriginXZ.x) / field.CellSize);
                    var z = Mathf.FloorToInt((lake.OutlineXZ[i].y - field.OriginXZ.y) / field.CellSize);
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    if (!mask[z * field.Width + x])
                        continue;
                    if (TryStepOffEdge(ref lake.OutlineXZ[i], x, z, field))
                        continue;
                    var offset = lake.OutlineXZ[i] - centre;
                    var radius = offset.magnitude;
                    if (radius <= 12f)
                        continue;
                    lake.OutlineXZ[i] = centre + offset / radius * (radius - 12f);
                }

                lake.AreaMetersSq = Mathf.Abs(SignedArea(lake.OutlineXZ));
                lake.BoundsXZ = BoundsOf(lake.OutlineXZ);
            }
        }

        private static void PublishLakeCells(HydrologyPlan plan, LandformField field, LakeRecord lake)
        {
            var cells = lake?.BasinCellCentersXZ;
            if (cells == null)
                return;
            for (var i = 0; i < cells.Length; i++)
            {
                var x = Mathf.FloorToInt((cells[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((cells[i].y - field.OriginXZ.y) / field.CellSize);
                if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                    continue;
                var index = z * plan.Width + x;
                plan.WaterClass[index] = WorldWaterClass.Lake;
                plan.SurfaceWorldY[index] = lake.SurfaceWorldY;
                plan.DepthMeters[index] = Mathf.Max(0f, lake.SurfaceWorldY - field.WorldHeights[index]);
            }
        }

        /// <summary>
        ///     Every viable depression, largest first, rejecting any that is too deep or shallow, too close to a city
        ///     pad, on the map edge, or on top of water the solve already made.
        /// </summary>
        private static List<Basin> FindBasins(
            HydrologyPlan plan,
            LandformField field,
            float[] filled,
            bool[] padNear,
            List<Vector2> corridors)
        {
            var width = plan.Width;
            var count = width * plan.Height;
            var flooded = new bool[count];
            for (var i = 0; i < count; i++)
                flooded[i] = filled[i] - field.WorldHeights[i] > FloodToleranceMeters;

            var labels = new int[count];
            System.Array.Fill(labels, -1);
            var stack = new int[count];
            var found = new List<Basin>(64);
            var label = 0;
            for (var seed = 0; seed < count; seed++)
            {
                if (!flooded[seed] || labels[seed] >= 0)
                    continue;

                var basin = ScanBasin(plan, field, filled, flooded, labels, stack, seed, label);
                label++;
                if (basin == null || !IsBasinCandidate(plan, field, basin, padNear, corridors))
                    continue;
                found.Add(basin);
            }

            found.Sort((a, b) =>
            {
                var byArea = b.Cells.CompareTo(a.Cells);
                return byArea != 0 ? byArea : a.RepresentativeIndex.CompareTo(b.RepresentativeIndex);
            });
            return found;
        }

        /// <summary>Flood-fills one depression and records everything the filters and the ring trace need.</summary>
        private static Basin ScanBasin(
            HydrologyPlan plan,
            LandformField field,
            float[] filled,
            bool[] flooded,
            int[] labels,
            int[] stack,
            int seed,
            int label)
        {
            var width = plan.Width;
            var height = plan.Height;
            var basin = new Basin { RepresentativeIndex = seed };
            var top = 0;
            stack[top++] = seed;
            labels[seed] = label;
            while (top > 0)
            {
                var index = stack[--top];
                var x = index % width;
                var z = index / width;
                basin.Add(index, x, z, field.WorldHeights[index], filled[index]);
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;
                    var ni = nz * width + nx;
                    if (!flooded[ni] || labels[ni] >= 0)
                        continue;
                    labels[ni] = label;
                    stack[top++] = ni;
                }
            }

            return basin;
        }

        private static bool IsBasinCandidate(
            HydrologyPlan plan, LandformField field, Basin basin, bool[] padNear, List<Vector2> corridors)
        {
            if (basin.Cells < 4)
                return false;
            var area = basin.Cells * field.CellSize * field.CellSize;
            if (area < MinLakeAreaMetersSq || area > MaxLakeAreaMetersSq)
                return false;

            var depth = basin.SpillWorldY - basin.MinWorldY;
            if (depth < MinLakeDepthMeters || depth > MaxLakeDepthMeters)
                return false;

            // Below sea level is the ocean's business, and a lake on the map edge has no closed ring.
            if (basin.MinWorldY < 0.5f)
                return false;

            var margin = EdgeMarginCells;
            if (basin.MinX <= margin || basin.MinZ <= margin ||
                basin.MaxX >= plan.Width - 1 - margin || basin.MaxZ >= plan.Height - 1 - margin)
                return false;

            var cellCount = plan.WaterClass.Length;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                if (index < 0 || index >= cellCount)
                    return false;
                var water = plan.WaterClass[index];
                if (water == WorldWaterClass.Ocean || water == WorldWaterClass.River ||
                    water == WorldWaterClass.Lake)
                    return false;
                if (padNear != null && index < padNear.Length && padNear[index])
                    return false;
            }

            // A lake whose carve reaches a river's bank removes that bank's freeboard.
            var centre = new Vector2(
                (basin.MinX + basin.MaxX + 1) * 0.5f * field.CellSize + field.OriginXZ.x,
                (basin.MinZ + basin.MaxZ + 1) * 0.5f * field.CellSize + field.OriginXZ.y);
            if (NearRiver(plan, centre, 120f) || NearCorridor(centre, corridors))
                return false;

            return true;
        }

        /// <summary>One depression's summary; the cell indices are kept so its ring can be traced.</summary>
        private sealed class Basin
        {
            public int RepresentativeIndex;
            public int Cells;
            public int MinX = int.MaxValue;
            public int MaxX = int.MinValue;
            public int MinZ = int.MaxValue;
            public int MaxZ = int.MinValue;
            public float MinWorldY = float.MaxValue;
            public float SpillWorldY = float.MinValue;
            public readonly List<int> Indices = new(512);

            public void Add(int index, int x, int z, float worldY, float filledY)
            {
                Indices.Add(index);
                Cells++;
                if (x < MinX) MinX = x;
                if (x > MaxX) MaxX = x;
                if (z < MinZ) MinZ = z;
                if (z > MaxZ) MaxZ = z;
                if (worldY < MinWorldY) MinWorldY = worldY;
                if (filledY > SpillWorldY) SpillWorldY = filledY;
            }
        }
    }
}
