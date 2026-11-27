using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Inputs for one landmark plan. All are read-only; the planner never mutates the world.</summary>
    public sealed class WorldLandmarkPlannerArgs
    {
        public int Seed;
        public LandformField Field;
        public IReadOnlyList<WorldCitySite> CitySites = Array.Empty<WorldCitySite>();
        public HydrologyPlan Hydrology;
        public IReadOnlyList<CityFlattenPad> CityPads = Array.Empty<CityFlattenPad>();
        public IReadOnlyList<RoadPolyline> Roads = Array.Empty<RoadPolyline>();
        public float SeaLevelWorldY;
    }

    /// <summary>
    ///     W12 landmark planner: a lighthouse on a headland near every port city, radio masts on the highest
    ///     peaks, a water tower per town, one dam at a lake outlet, a quarry and a wind farm on ridges, and a
    ///     dirt access spur wherever the site is off-road. Deterministic: no RNG, ties break by cell order.
    /// </summary>
    public static partial class WorldLandmarkPlanner
    {
        private const float PortReachMeters = 600f;
        private const float PortRadiusMeters = 1500f;
        private const float WetDepthMeters = 0.05f;
        private const float RoadClearanceMeters = 30f;
        private const float OnRoadMeters = 60f;
        private const int LighthouseCandidates = 32;
        private const int RidgeCandidates = 512;

        public static WorldLandmarkPlan Plan(WorldLandmarkPlannerArgs args)
        {
            var landmarks = new List<LandmarkSite>(64);
            var ports = new List<LandmarkPort>(16);
            if (args?.Field == null || args.CitySites == null)
                return new WorldLandmarkPlan { Seed = args?.Seed ?? 0, Ports = ports, Landmarks = landmarks };

            var grid = GridData.Build(args);
            FindPorts(args, ports);
            PlanLighthouses(grid, args, ports, landmarks);
            PlanRidges(grid, args, landmarks);
            PlanTowers(grid, args, landmarks);
            PlanDam(grid, args, landmarks);
            AttachAccess(args.Roads, landmarks);
            return new WorldLandmarkPlan { Seed = args.Seed, Ports = ports, Landmarks = landmarks };
        }

        private static void FindPorts(WorldLandmarkPlannerArgs args, List<LandmarkPort> ports)
        {
            var rivers = args.Hydrology?.Rivers;
            if (rivers == null) return;
            for (var i = 0; i < args.CitySites.Count; i++)
            {
                var site = args.CitySites[i];
                if (site == null) continue;
                var reach = Mathf.Max(site.HalfWidthMeters, site.HalfDepthMeters) + PortReachMeters;
                var best = reach;
                var point = default(Vector2);
                var found = false;
                for (var r = 0; r < rivers.Length; r++)
                {
                    var river = rivers[r];
                    if (river == null || !river.HasOceanMouth) continue;
                    var distance = Vector2.Distance(site.CenterXZ, river.OceanMouthXZ);
                    if (distance > best) continue;
                    best = distance;
                    point = river.OceanMouthXZ;
                    found = true;
                }

                if (!found) continue;
                ports.Add(new LandmarkPort
                {
                    Name = site.DisplayName,
                    SiteType = site.SiteType.ToString(),
                    CenterXZ = site.CenterXZ,
                    Point = point
                });
            }
        }

        private static void PlanLighthouses(GridData grid, WorldLandmarkPlannerArgs args,
            IReadOnlyList<LandmarkPort> ports, List<LandmarkSite> landmarks)
        {
            for (var p = 0; p < ports.Count; p++)
            {
                var port = ports[p];
                var center = grid.CellOf(port.Point);
                var radius = Mathf.CeilToInt(PortRadiusMeters / grid.Cell) + 1;
                var bestScore = new float[LighthouseCandidates];
                var bestCell = new int[LighthouseCandidates];
                for (var i = 0; i < LighthouseCandidates; i++)
                {
                    bestScore[i] = float.NegativeInfinity;
                    bestCell[i] = -1;
                }

                var x0 = Mathf.Max(0, center.x - radius);
                var x1 = Mathf.Min(grid.Width - 1, center.x + radius);
                var z0 = Mathf.Max(0, center.y - radius);
                var z1 = Mathf.Min(grid.Height - 1, center.y + radius);
                for (var z = z0; z <= z1; z++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        var index = z * grid.Width + x;
                        if (!grid.Headland[index]) continue;
                        var world = grid.CellCenter(x, z);
                        var distance = Vector2.Distance(world, port.Point);
                        if (distance > PortRadiusMeters) continue;
                        var score = grid.Frac5[index] * 1000f + grid.Heights[index] * 0.5f - distance * 0.05f;
                        if (score <= bestScore[LighthouseCandidates - 1]) continue;
                        InsertCandidate(bestScore, bestCell, score, index);
                    }
                }

                for (var c = 0; c < LighthouseCandidates; c++)
                {
                    var index = bestCell[c];
                    if (index < 0) break;
                    var x = index % grid.Width;
                    var z = index / grid.Width;
                    var world = grid.CellCenter(x, z);
                    if (InPad(args.CityPads, world, 10f)) continue;
                    if (NearestRoad(args.Roads, world, out _) < RoadClearanceMeters) continue;
                    if (!VisibleFromSea(grid, world, grid.Heights[index])) continue;
                    if (TooClose(landmarks, world, LandmarkKind.Lighthouse, 250f)) continue;
                    landmarks.Add(new LandmarkSite
                    {
                        Kind = LandmarkKind.Lighthouse,
                        CenterXZ = world,
                        HeightWorldY = grid.Heights[index],
                        PortName = port.Name,
                        PortPoint = port.Point,
                        PortDistanceMeters = Vector2.Distance(world, port.Point)
                    });
                    break;
                }
            }
        }

        private static bool VisibleFromSea(GridData grid, Vector2 point, float height)
        {
            for (var angle = 0; angle < 24; angle++)
            {
                var radians = angle * Mathf.PI / 12f;
                var direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                for (var step = 1; step <= 20; step++)
                {
                    var sample = point + direction * (step * grid.Cell);
                    if (grid.SampleHeight(sample) > height + 1f) break;
                    if (grid.IsWater(sample)) return true;
                }
            }

            return false;
        }

        private static void InsertCandidate(float[] scores, int[] cells, float score, int cell)
        {
            var at = scores.Length - 1;
            while (at > 0 && scores[at - 1] < score)
            {
                scores[at] = scores[at - 1];
                cells[at] = cells[at - 1];
                at--;
            }

            scores[at] = score;
            cells[at] = cell;
        }

        private static bool TooClose(List<LandmarkSite> landmarks, Vector2 point, LandmarkKind kind, float radius)
        {
            for (var i = 0; i < landmarks.Count; i++)
            {
                var other = landmarks[i];
                if (other.Kind != kind) continue;
                if (Vector2.Distance(other.CenterXZ, point) < radius) return true;
            }

            return false;
        }

        private static bool TooCloseAny(List<LandmarkSite> landmarks, Vector2 point, float radius)
        {
            for (var i = 0; i < landmarks.Count; i++)
                if (Vector2.Distance(landmarks[i].CenterXZ, point) < radius) return true;
            return false;
        }

        private static bool InPad(IReadOnlyList<CityFlattenPad> pads, Vector2 point, float margin)
        {
            if (pads == null) return false;
            for (var i = 0; i < pads.Count; i++)
            {
                var bounds = pads[i].PlateauBoundsXZ;
                if (point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
                    point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin) return true;
            }

            return false;
        }

        private static float NearestRoad(IReadOnlyList<RoadPolyline> roads, Vector2 point, out Vector2 nearest)
        {
            var best = float.MaxValue;
            nearest = point;
            if (roads == null) return best;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r]?.pointsXZ;
                if (points == null || points.Count < 2) continue;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    var ab = b - a;
                    var lengthSq = ab.sqrMagnitude;
                    if (lengthSq < 1e-6f) continue;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
                    var q = a + ab * t;
                    var distance = Vector2.Distance(point, q);
                    if (distance >= best) continue;
                    best = distance;
                    nearest = q;
                }
            }

            return best;
        }

        /// <summary>Raster views the planner derives once; every array is allocated outside the cell loops.</summary>
        private sealed class GridData
        {
            public int Width;
            public int Height;
            public float Cell;
            public Vector2 Origin;
            public float[] Heights;
            public float[] Frac2;
            public float[] Frac5;
            public float[] Slope;
            public bool[] Water;
            public bool[] Wet;
            public bool[] Headland;

            public static GridData Build(WorldLandmarkPlannerArgs args)
            {
                var field = args.Field;
                var width = field.Width;
                var height = field.Height;
                var count = width * height;
                var grid = new GridData
                {
                    Width = width,
                    Height = height,
                    Cell = field.CellSize,
                    Origin = field.OriginXZ,
                    Heights = field.WorldHeights,
                    Water = new bool[count],
                    Wet = new bool[count],
                    Headland = new bool[count]
                };
                var wet = grid.Wet;
                var depth = args.Hydrology?.DepthMeters;
                var depthUsable = depth != null && depth.Length == count;
                var sea = args.SeaLevelWorldY;
                for (var i = 0; i < count; i++)
                {
                    grid.Water[i] = grid.Heights[i] <= sea;
                    wet[i] = depthUsable && depth[i] > WetDepthMeters;
                }

                var slope = Slope(grid.Heights, width, height, grid.Cell);
                grid.Slope = slope;
                grid.Frac2 = RingFraction(grid.Water, width, height, 2, 16);
                grid.Frac5 = RingFraction(grid.Water, width, height, 5, 32);
                for (var i = 0; i < count; i++)
                {
                    grid.Headland[i] = !grid.Water[i] && !wet[i] && grid.Heights[i] > sea + 3f &&
                                       slope[i] <= 35f && grid.Frac2[i] >= 0.30f && grid.Frac5[i] >= 0.42f;
                }

                return grid;
            }

            public int Index(int x, int z) => z * Width + x;

            public Vector2 CellCenter(int x, int z) =>
                Origin + new Vector2((x + 0.5f) * Cell, (z + 0.5f) * Cell);

            public Vector2Int CellOf(Vector2 point)
            {
                var x = Mathf.Clamp((int)((point.x - Origin.x) / Cell), 0, Width - 1);
                var z = Mathf.Clamp((int)((point.y - Origin.y) / Cell), 0, Height - 1);
                return new Vector2Int(x, z);
            }

            public float SampleHeight(Vector2 point)
            {
                var cell = CellOf(point);
                return Heights[Index(cell.x, cell.y)];
            }

            public bool IsWater(Vector2 point)
            {
                var cell = CellOf(point);
                return Water[Index(cell.x, cell.y)];
            }
        }

        private static float[] Slope(float[] heights, int width, int height, float cell)
        {
            var slope = new float[width * height];
            for (var z = 0; z < height; z++)
            {
                var z0 = Mathf.Max(0, z - 1);
                var z1 = Mathf.Min(height - 1, z + 1);
                for (var x = 0; x < width; x++)
                {
                    var x0 = Mathf.Max(0, x - 1);
                    var x1 = Mathf.Min(width - 1, x + 1);
                    var gx = (heights[z * width + x1] - heights[z * width + x0]) / ((x1 - x0) * cell);
                    var gz = (heights[z1 * width + x] - heights[z0 * width + x]) / ((z1 - z0) * cell);
                    slope[z * width + x] = Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg;
                }
            }

            return slope;
        }

        private static float[] RingFraction(bool[] mask, int width, int height, int radius, int samples)
        {
            var offsetX = new int[samples];
            var offsetZ = new int[samples];
            for (var i = 0; i < samples; i++)
            {
                var angle = 2f * Mathf.PI * i / samples;
                offsetX[i] = Mathf.RoundToInt(radius * Mathf.Cos(angle));
                offsetZ[i] = Mathf.RoundToInt(radius * Mathf.Sin(angle));
            }

            var fraction = new float[width * height];
            var inverse = 1f / samples;
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var wet = 0;
                    for (var i = 0; i < samples; i++)
                    {
                        var sx = x + offsetX[i];
                        var sz = z + offsetZ[i];
                        // The map boundary is not sea. Counting out-of-grid samples as wet made a
                        // cell on the grid edge look like a headland.
                        if (sx >= 0 && sz >= 0 && sx < width && sz < height && mask[sz * width + sx]) wet++;
                    }

                    fraction[z * width + x] = wet * inverse;
                }
            }

            return fraction;
        }
    }
}
