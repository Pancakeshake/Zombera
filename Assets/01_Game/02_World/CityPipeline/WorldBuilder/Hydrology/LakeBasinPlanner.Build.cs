using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Turns one filled depression into a lake record plus the outlet river that drains it, publishes both into
    ///     the plan raster, and writes the map overlay export.
    /// </summary>
    public static partial class LakeBasinPlanner
    {
        private readonly struct Edge
        {
            public readonly int Ax;
            public readonly int Az;
            public readonly int Bx;
            public readonly int Bz;

            public Edge(int ax, int az, int bx, int bz)
            {
                Ax = ax;
                Az = az;
                Bx = bx;
                Bz = bz;
            }
        }

        private static bool PlanOneBasin(
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile,
            Basin basin,
            float[] filled,
            List<LakeRecord> lakes,
            List<RiverPolyline> rivers,
            bool[] padCells)
        {
            var ring = TraceRing(plan, field, basin);
            if (ring == null || ring.Length < 4)
                return false;

            var surface = basin.SpillWorldY;
            var depth = Mathf.Max(MinLakeDepthMeters, surface - basin.MinWorldY);
            var outline = ring;
            if (SignedArea(outline) < 0f)
                System.Array.Reverse(outline);

            // A shore must meander. The gate's 0.85 circularity only needs ratio 1.085, so the kept-lake
            // floor (1.25) keeps a margin while admitting real, slightly-round basins.
            if (ShoreRatio(outline) < MinKeptShoreRatio)
                return false;

            // The lowest cell just outside the basin is the sill. The outlet starts on the basin's own side of it so
            // the river's source is inside the ring and the topology linker can see the junction.
            if (!TryFindOutlet(plan, basin, filled, out var insideOutlet, out var sill))
                return false;
            if (!TryRouteOutlet(plan, field, filled, basin, insideOutlet, sill, out var points, out var oceanMouth,
                    padCells))
                return false;

            // The river starts on the basin's own side of the sill. That cell is a flooded basin cell, so it is
            // already lake surface; snapping it onto the ring could pick a shore vertex hundreds of metres up a wall.

            var lakeId = StableId(GeneratedLakeTag, basin.RepresentativeIndex, surface);
            var riverId = StableId(GeneratedRiverTag, basin.RepresentativeIndex, surface);
            var lake = new LakeRecord
            {
                StableId = lakeId,
                CenterXZ = Centroid(outline),
                SurfaceWorldY = surface,
                AreaMetersSq = basin.Cells * field.CellSize * field.CellSize,
                MaxDepthMeters = depth,
                BoundsXZ = BoundsOf(outline),
                OutlineXZ = outline,
                EstimatedVolumeMetersCubed = basin.Cells * field.CellSize * field.CellSize * depth * 0.5f,
                BasinCellCentersXZ = CellCenters(plan, field, outline)
            };

            var river = new RiverPolyline
            {
                StableId = riverId,
                RiverSystemStableId = lakeId,
                Kind = oceanMouth ? RiverKind.MainStem : RiverKind.Tributary,
                PointsXZ = points,
                WidthMeters = Constant(points.Length, LakeOutletWidthMeters(profile)),
                DepthMeters = Constant(points.Length, 1.5f),
                FlowAccumulation = basin.Cells,
                HasConfluence = !oceanMouth,
                ConfluenceXZ = oceanMouth ? Vector2.zero : points[points.Length - 1],
                HasOceanMouth = oceanMouth,
                OceanMouthXZ = oceanMouth ? points[points.Length - 1] : Vector2.zero,
                SourceLakeStableId = lakeId
            };

            HydrologySolver.MeanderRoutedInsideValley(river, field, plan.PadProtectionMask,
                plan.PadProtectionMask, profile);
            lake.HasOutlet = true;
            lake.OutletXZ = points[0];            lake.OutletRiverStableId = riverId;
            lake.ConnectedRiverSystemStableId = lakeId;

            lakes.Add(lake);
            rivers.Add(river);
            PublishRaster(plan, field, basin, surface, points);
            return true;
        }

        private static float LakeOutletWidthMeters(HydrologyProfile profile) =>
            Mathf.Max(8f, profile.RiverWidthMeters * 0.5f);

        private static float[] Constant(int count, float value)
        {
            var values = new float[count];
            for (var i = 0; i < count; i++)
                values[i] = value;
            return values;
        }

        private static ulong StableId(ulong tag, int representative, float surface)
        {
            var hash = 14695981039346656037UL;
            hash = Mix(hash, (uint)representative);
            hash = Mix(hash, (uint)Mathf.RoundToInt(surface * 100f));
            hash = Mix(hash, (uint)representative * 2654435761U);
            return tag | (hash & 0x0000FFFFFFFFFFFFUL);
        }

        private static ulong Mix(ulong hash, uint value)
        {
            hash ^= value;
            return hash * 1099511628211UL;
        }

        /// <summary>
        ///     Traces the outer boundary of the flooded cells on the cell-corner grid, then drops collinear corners.
        /// </summary>
        private static Vector2[] TraceRing(HydrologyPlan plan, LandformField field, Basin basin)
        {
            var w = basin.MaxX - basin.MinX + 1;
            var h = basin.MaxZ - basin.MinZ + 1;
            var inside = new bool[w * h];
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                var x = index % plan.Width;
                var z = index / plan.Width;
                inside[(z - basin.MinZ) * w + (x - basin.MinX)] = true;
            }

            var edges = new List<Edge>(basin.Cells * 2);
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                var x = index % plan.Width;
                var z = index / plan.Width;
                bool north = z < basin.MaxZ && inside[(z + 1 - basin.MinZ) * w + (x - basin.MinX)];
                bool south = z > basin.MinZ && inside[(z - 1 - basin.MinZ) * w + (x - basin.MinX)];
                bool east = x < basin.MaxX && inside[(z - basin.MinZ) * w + (x + 1 - basin.MinX)];
                bool west = x > basin.MinX && inside[(z - basin.MinZ) * w + (x - 1 - basin.MinX)];
                if (!north) edges.Add(new Edge(x, z + 1, x + 1, z + 1));
                if (!south) edges.Add(new Edge(x + 1, z, x, z));
                if (!east) edges.Add(new Edge(x + 1, z + 1, x + 1, z));
                if (!west) edges.Add(new Edge(x, z, x, z + 1));
            }

            var next = new Dictionary<int, int>(edges.Count);
            for (var i = 0; i < edges.Count; i++)
                next[edges[i].Ax + edges[i].Az * (plan.Width + 1)] = i;

            var used = new bool[edges.Count];
            var best = new List<Vector2>();
            var loop = new List<Vector2>();
            for (var start = 0; start < edges.Count; start++)
            {
                if (used[start])
                    continue;

                loop.Clear();
                var edge = start;
                for (var guard = 0; guard <= edges.Count; guard++)
                {
                    if (used[edge])
                        break;
                    used[edge] = true;
                    loop.Add(Corner(field, edges[edge].Ax, edges[edge].Az));
                    if (!next.TryGetValue(edges[edge].Bx + edges[edge].Bz * (plan.Width + 1), out var follow))
                        break;
                    edge = follow;
                    if (edge == start)
                        break;
                }

                if (loop.Count > best.Count)
                {
                    var swap = best;
                    best = loop;
                    loop = swap;
                }
            }

            if (best.Count < 4)
                return null;
            // The ring IS the basin's spill contour; keep it (no inset) so the water reaches the
            // shoreline the pour-fill chose instead of stopping half a cell short of it.
            return Shrink(Smooth(Simplify(best)), 0f);
        }

        /// <summary>Pulls the shore in a little: a road or rail clipping the very edge then misses the water.</summary>
        private static Vector2[] Shrink(Vector2[] ring, float inset)
        {
            var centre = Centroid(ring);
            for (var i = 0; i < ring.Length; i++)
            {
                var offset = ring[i] - centre;
                var radius = offset.magnitude;
                if (radius <= inset + 1f)
                    continue;
                ring[i] = centre + offset / radius * (radius - inset);
            }

            return ring;
        }

        /// <summary>One Chaikin pass: rounds the cell boundary's right-angle stair-steps into a shore.</summary>
        private static Vector2[] Smooth(Vector2[] ring)
        {
            var count = ring.Length;
            var smoothed = new Vector2[count * 2];
            for (var i = 0; i < count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % count];
                smoothed[i * 2] = a * 0.75f + b * 0.25f;
                smoothed[i * 2 + 1] = a * 0.25f + b * 0.75f;
            }

            return smoothed;
        }

        private static Vector2 Corner(LandformField field, int x, int z) =>
            field.OriginXZ + new Vector2(x * field.CellSize, z * field.CellSize);

        private static Vector2[] Simplify(List<Vector2> points)
        {
            var kept = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                var prev = points[(i - 1 + points.Count) % points.Count];
                var cur = points[i];
                var nextPoint = points[(i + 1) % points.Count];
                var a = cur - prev;
                var b = nextPoint - cur;
                if (Mathf.Abs(a.x * b.y - a.y * b.x) < 1e-4f && Vector2.Dot(a, b) >= 0f)
                    continue;
                kept.Add(cur);
            }

            return kept.Count >= 4 ? kept.ToArray() : points.ToArray();
        }

        /// <summary>Perimeter over the perimeter of a circle of the same area. One is a perfect circle.</summary>
        private static float ShoreRatio(IReadOnlyList<Vector2> ring)        {
            var area = Mathf.Abs(SignedArea(ring));
            if (area <= 1f)
                return 1f;

            var perimeter = 0f;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                perimeter += Vector2.Distance(ring[j], ring[i]);
            return perimeter / (2f * Mathf.Sqrt(Mathf.PI * area));
        }

        private static float SignedArea(IReadOnlyList<Vector2> ring)
        {
            var sum = 0f;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                sum += ring[j].x * ring[i].y - ring[i].x * ring[j].y;
            return sum * 0.5f;
        }

        private static Vector2 Centroid(IReadOnlyList<Vector2> ring)
        {
            var area = SignedArea(ring);
            if (Mathf.Abs(area) < 1e-3f)
            {
                var mean = Vector2.zero;
                for (var i = 0; i < ring.Count; i++)
                    mean += ring[i];
                return mean / Mathf.Max(1, ring.Count);
            }

            var centroid = Vector2.zero;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var cross = ring[j].x * ring[i].y - ring[i].x * ring[j].y;
                centroid += (ring[j] + ring[i]) * cross;
            }

            return centroid / (6f * area);
        }

        private static Rect BoundsOf(IReadOnlyList<Vector2> ring)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < ring.Count; i++)
            {
                if (ring[i].x < minX) minX = ring[i].x;
                if (ring[i].x > maxX) maxX = ring[i].x;
                if (ring[i].y < minZ) minZ = ring[i].y;
                if (ring[i].y > maxZ) maxZ = ring[i].y;
            }

            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        /// <summary>The mask cells are the smoothed ring's interior, so water and shore are one shape.</summary>
        private static Vector2[] CellCenters(HydrologyPlan plan, LandformField field, Vector2[] ring)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < ring.Length; i++)
            {
                if (ring[i].x < minX) minX = ring[i].x;
                if (ring[i].x > maxX) maxX = ring[i].x;
                if (ring[i].y < minZ) minZ = ring[i].y;
                if (ring[i].y > maxZ) maxZ = ring[i].y;
            }

            var x0 = Mathf.Max(0, Mathf.FloorToInt((minX - field.OriginXZ.x) / field.CellSize));
            var x1 = Mathf.Min(plan.Width - 1, Mathf.CeilToInt((maxX - field.OriginXZ.x) / field.CellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((minZ - field.OriginXZ.y) / field.CellSize));
            var z1 = Mathf.Min(plan.Height - 1, Mathf.CeilToInt((maxZ - field.OriginXZ.y) / field.CellSize));
            var centers = new List<Vector2>(256);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var centre = field.CellCenterXZ(x, z);
                    if (Contains(ring, centre))
                        centers.Add(centre);
                }
            }

            return centers.ToArray();
        }

        private static Vector2[] Decimate(List<Vector2> path)
        {
            if (path.Count <= 120)
                return path.ToArray();

            var step = Mathf.CeilToInt(path.Count / 120f);
            var kept = new List<Vector2>(path.Count / step + 2);
            for (var i = 0; i < path.Count; i += step)
                kept.Add(path[i]);
            if (kept[kept.Count - 1] != path[path.Count - 1])
                kept.Add(path[path.Count - 1]);
            return kept.ToArray();
        }

        /// <summary>Classifies the new lake and outlet cells so every later pass sees the same water the carve digs.</summary>
        private static void PublishRaster(
            HydrologyPlan plan, LandformField field, Basin basin, float surface, Vector2[] outlet)
        {
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                if (index < 0 || index >= plan.WaterClass.Length)
                    continue;
                plan.WaterClass[index] = WorldWaterClass.Lake;
                plan.SurfaceWorldY[index] = surface;
                plan.DepthMeters[index] = Mathf.Max(0f, surface - field.WorldHeights[index]);
            }

            for (var i = 0; i < outlet.Length; i++)
            {
                var x = Mathf.FloorToInt((outlet[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((outlet[i].y - field.OriginXZ.y) / field.CellSize);
                if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                    continue;
                var index = z * plan.Width + x;
                if (plan.WaterClass[index] == WorldWaterClass.Lake ||
                    plan.WaterClass[index] == WorldWaterClass.Ocean)
                    continue;
                plan.WaterClass[index] = WorldWaterClass.River;
                plan.SurfaceWorldY[index] = field.WorldHeights[index];
                plan.DepthMeters[index] = 0.5f;
            }
        }

        /// <summary>The spread of the plan's water surface over this lake's own mask cells.</summary>
        private static void SurfaceRange(
            HydrologyPlan plan, LakeRecord lake, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            var cells = lake.BasinCellCentersXZ;
            if (cells == null)
                return;
            for (var i = 0; i < cells.Length; i++)
            {
                var x = Mathf.FloorToInt((cells[i].x - plan.OriginXZ.x) / plan.CellSizeMeters);
                var z = Mathf.FloorToInt((cells[i].y - plan.OriginXZ.y) / plan.CellSizeMeters);
                if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                    continue;
                var index = z * plan.Width + x;
                if (plan.WaterClass[index] != WorldWaterClass.Lake)
                    continue;
                var surface = plan.SurfaceWorldY[index];
                if (surface < min) min = surface;
                if (surface > max) max = surface;
            }

            if (min > max)
                min = max = lake.SurfaceWorldY;
        }

        /// <summary>Writes the solid-water overlay data. No-op outside the offline map runner.</summary>
        private static void ExportFeature(HydrologyPlan plan, int generated)
        {
            if (!WorldFeatureExport.Enabled)
                return;

            var sb = new StringBuilder(1 << 16);
            sb.Append("{\"generated\":").Append(generated).Append(",\"lakes\":[");
            var lakes = plan.Lakes ?? System.Array.Empty<LakeRecord>();
            var written = 0;
            for (var l = 0; l < lakes.Length; l++)
            {
                var lake = lakes[l];
                if (lake?.OutlineXZ == null || lake.OutlineXZ.Length < 3)
                    continue;
                if (written++ > 0)
                    sb.Append(',');
                SurfaceRange(plan, lake, out var surfaceMin, out var surfaceMax);
                sb.Append("{\"id\":").Append(lake.StableId)
                    .Append(",\"generated\":")
                    .Append((lake.StableId & GeneratedLakeMask) == GeneratedLakeTag ? "true" : "false")
                    .Append(",\"surface\":").Append(Number(lake.SurfaceWorldY))
                    .Append(",\"surfaceMin\":").Append(Number(surfaceMin))
                    .Append(",\"surfaceMax\":").Append(Number(surfaceMax))
                    .Append(",\"outlet\":[").Append(Number(lake.OutletXZ.x)).Append(',')
                    .Append(Number(lake.OutletXZ.y)).Append("],\"outline\":");
                AppendPoints(sb, lake.OutlineXZ);
                sb.Append('}');
            }

            sb.Append("],\"rivers\":[");
            var rivers = plan.Rivers ?? System.Array.Empty<RiverPolyline>();
            written = 0;
            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                    continue;
                if (river.SourceLakeStableId == 0)
                    continue;
                if (written++ > 0)
                    sb.Append(',');
                sb.Append("{\"id\":").Append(river.StableId)
                    .Append(",\"lake\":").Append(river.SourceLakeStableId)
                    .Append(",\"ocean\":").Append(river.HasOceanMouth ? "true" : "false")
                    .Append(",\"points\":");
                AppendPoints(sb, river.PointsXZ);
                sb.Append('}');
            }

            sb.Append("]}");
            WorldFeatureExport.Write("w3_lakes", sb.ToString());
        }

        private static void AppendPoints(StringBuilder sb, Vector2[] points)
        {
            sb.Append('[');
            for (var i = 0; i < points.Length; i++)
            {
                if (i > 0)
                    sb.Append(',');
                sb.Append(Number(points[i].x)).Append(',').Append(Number(points[i].y));
            }

            sb.Append(']');
        }

        private static string Number(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
