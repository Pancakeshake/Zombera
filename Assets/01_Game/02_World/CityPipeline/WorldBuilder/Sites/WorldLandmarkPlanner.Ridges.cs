using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldLandmarkPlanner
    {
        /// <summary>Masts, quarry and wind farm: ridge sites above the height cut, off roads and pads.</summary>
        private static void PlanRidges(GridData grid, WorldLandmarkPlannerArgs args, List<LandmarkSite> landmarks)
        {
            var count = grid.Width * grid.Height;
            var prominence = Prominence(grid.Heights, grid.Width, grid.Height);
            LandPercentiles(grid, out var p75, out var p85, out var p95);
            var mastMask = new bool[count];
            var quarryMask = new bool[count];
            var windMask = new bool[count];
            var mastScore = new float[count];
            var quarryScore = new float[count];
            var windScore = new float[count];
            for (var i = 0; i < count; i++)
            {
                var land = !grid.Water[i] && !grid.Wet[i];
                var height = grid.Heights[i];
                var slope = grid.Slope[i];
                var relief = prominence[i];
                mastMask[i] = land && height >= p95 && relief >= 0f;
                mastScore[i] = height + relief;
                quarryMask[i] = land && height >= p75 && slope >= 4f && relief >= 0f;
                quarryScore[i] = slope + relief * 0.5f;
                windMask[i] = land && height >= p85 && slope >= 3f && slope <= 22f && relief >= 0f;
                windScore[i] = height + relief;
            }

            for (var pass = 0; pass < 2; pass++)
            {
                if (!TryPick(grid, args, mastMask, mastScore, 800f, landmarks, out var cell)) break;
                landmarks.Add(new LandmarkSite
                {
                    Kind = LandmarkKind.RadioMast,
                    CenterXZ = grid.CellCenter(cell % grid.Width, cell / grid.Width),
                    HeightWorldY = grid.Heights[cell],
                    RidgeRelief = prominence[cell]
                });
            }

            if (TryPick(grid, args, quarryMask, quarryScore, 600f, landmarks, out var quarry))
            {
                landmarks.Add(new LandmarkSite
                {
                    Kind = LandmarkKind.Quarry,
                    CenterXZ = grid.CellCenter(quarry % grid.Width, quarry / grid.Width),
                    HeightWorldY = grid.Heights[quarry],
                    RidgeRelief = prominence[quarry]
                });
            }

            if (TryPick(grid, args, windMask, windScore, 300f, landmarks, out var wind))
            {
                landmarks.Add(new LandmarkSite
                {
                    Kind = LandmarkKind.WindFarm,
                    CenterXZ = grid.CellCenter(wind % grid.Width, wind / grid.Width),
                    HeightWorldY = grid.Heights[wind],
                    RidgeRelief = prominence[wind]
                });
            }
        }

        private static bool TryPick(GridData grid, WorldLandmarkPlannerArgs args, bool[] mask, float[] score,
            float minDistance, List<LandmarkSite> landmarks, out int cell)
        {
            var topScore = new float[RidgeCandidates];
            var topCell = new int[RidgeCandidates];
            for (var i = 0; i < RidgeCandidates; i++)
            {
                topScore[i] = float.NegativeInfinity;
                topCell[i] = -1;
            }

            for (var i = 0; i < mask.Length; i++)
            {
                if (!mask[i] || score[i] <= topScore[RidgeCandidates - 1]) continue;
                var at = RidgeCandidates - 1;
                while (at > 0 && topScore[at - 1] < score[i])
                {
                    topScore[at] = topScore[at - 1];
                    topCell[at] = topCell[at - 1];
                    at--;
                }

                topScore[at] = score[i];
                topCell[at] = i;
            }

            for (var c = 0; c < RidgeCandidates; c++)
            {
                if (topCell[c] < 0) break;
                var point = grid.CellCenter(topCell[c] % grid.Width, topCell[c] / grid.Width);
                if (InPad(args.CityPads, point, 10f)) continue;
                if (NearestRoad(args.Roads, point, out _) < RoadClearanceMeters) continue;
                if (TooCloseAny(landmarks, point, minDistance)) continue;
                cell = topCell[c];
                return true;
            }

            cell = -1;
            return false;
        }

        private static void LandPercentiles(GridData grid, out float p75, out float p85, out float p95)
        {
            var values = new float[grid.Heights.Length];
            var count = 0;
            for (var i = 0; i < values.Length; i++)
            {
                if (grid.Water[i] || grid.Wet[i]) continue;
                values[count++] = grid.Heights[i];
            }

            if (count == 0)
            {
                p75 = p85 = p95 = float.MaxValue;
                return;
            }

            Array.Sort(values, 0, count);
            p75 = values[Mathf.Clamp((int)(0.75f * (count - 1)), 0, count - 1)];
            p85 = values[Mathf.Clamp((int)(0.85f * (count - 1)), 0, count - 1)];
            p95 = values[Mathf.Clamp((int)(0.95f * (count - 1)), 0, count - 1)];
        }

        private static float[] Prominence(float[] heights, int width, int height)
        {
            var stride = width + 1;
            var prefix = new float[stride * (height + 1)];
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = z * width + x;
                    prefix[(z + 1) * stride + x + 1] = heights[index] +
                        prefix[z * stride + x + 1] + prefix[(z + 1) * stride + x] - prefix[z * stride + x];
                }
            }

            var prominence = new float[width * height];
            for (var z = 0; z < height; z++)
            {
                var z0 = Mathf.Max(0, z - 2);
                var z1 = Mathf.Min(height, z + 3);
                for (var x = 0; x < width; x++)
                {
                    var x0 = Mathf.Max(0, x - 2);
                    var x1 = Mathf.Min(width, x + 3);
                    var sum = prefix[z1 * stride + x1] - prefix[z0 * stride + x1] -
                              prefix[z1 * stride + x0] + prefix[z0 * stride + x0];
                    var cells = (z1 - z0) * (x1 - x0);
                    prominence[z * width + x] = heights[z * width + x] - sum / cells;
                }
            }

            return prominence;
        }
    }
}
