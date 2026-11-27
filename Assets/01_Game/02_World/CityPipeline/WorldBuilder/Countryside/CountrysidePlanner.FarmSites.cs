using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float OpenFarmLatticeMeters = 45f;
        private const float OpenFarmJitterMeters = 15f;
        private const float OpenFarmSampleBucketMeters = 300f;
        private const float OpenFarmYardRadiusMeters = 45f;
        private const float OpenFarmLaneScorePerMeter = 0.002f;
        private const int OpenFarmLaneRetries = 3;

        private struct FarmRoadSample
        {
            public Vector2 Point;
            public CountrysideRoad Road;
        }

        private struct FarmSiteCandidate
        {
            public int Lattice;
            public Vector2 Center;
            public float Score;
            public int Sample;
        }

        /// <summary>Sites farms in open land reached only by a lane, flattest yard first.</summary>
        private static void PlaceOpenLandFarms(Context context)
        {
            var samples = new List<FarmRoadSample>();
            var buckets = new Dictionary<long, List<int>>();
            BuildFarmSamples(context, samples, buckets);
            var candidates = new List<FarmSiteCandidate>();
            CollectFarmCandidates(context, samples, buckets, candidates);
            // Stable order: ties fall back to the lattice index.
            candidates.Sort((a, b) =>
            {
                var compare = a.Score.CompareTo(b.Score);
                return compare != 0 ? compare : a.Lattice.CompareTo(b.Lattice);
            });
            var skip = new List<int>(OpenFarmLaneRetries + 1);
            foreach (var candidate in candidates)
                TryFarmCandidate(context, samples, buckets, candidate, skip);
        }

        private static void BuildFarmSamples(Context context, List<FarmRoadSample> samples,
            Dictionary<long, List<int>> buckets)
        {
            foreach (var road in context.Roads)
            {
                WalkPolyline(road.Points, context.Set.FarmRoadStepMeters, (point, _) =>
                {
                    var index = samples.Count;
                    samples.Add(new FarmRoadSample { Point = point, Road = road });
                    var key = SampleBucketKey(SampleBucketX(context, point.x), SampleBucketZ(context, point.y));
                    if (!buckets.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>();
                        buckets.Add(key, bucket);
                    }

                    bucket.Add(index);
                });
            }
        }

        private static void CollectFarmCandidates(Context context, List<FarmRoadSample> samples,
            Dictionary<long, List<int>> buckets, List<FarmSiteCandidate> candidates)
        {
            var latticeX = Mathf.Max(1, Mathf.CeilToInt(context.Cw * context.Cell / OpenFarmLatticeMeters));
            var latticeZ = Mathf.Max(1, Mathf.CeilToInt(context.Ch * context.Cell / OpenFarmLatticeMeters));
            var minTown = context.Set.FarmMinTownMeters;
            var maxTown = context.Set.FarmMaxTownMeters;
            var laneMax = context.Set.FarmLaneMaxMeters;
            var seed = context.In.Seed;
            for (var b = 0; b < latticeZ; b++)
            {
                for (var a = 0; a < latticeX; a++)
                {
                    var center = new Vector2(
                        context.In.OriginXZ.x + (a + 0.5f) * OpenFarmLatticeMeters +
                        (Hash01(seed, a, b, 11) - 0.5f) * 2f * OpenFarmJitterMeters,
                        context.In.OriginXZ.y + (b + 0.5f) * OpenFarmLatticeMeters +
                        (Hash01(seed, a, b, 12) - 0.5f) * 2f * OpenFarmJitterMeters);
                    var cell = CellAt(context, center);
                    if (cell < 0 || !context.Eligible[cell])
                        continue;
                    var town = context.TownDist[cell];
                    if (town < minTown || town > maxTown)
                        continue;
                    var nearest = FindNearestFarmSample(context, samples, buckets, center, laneMax, null);
                    if (nearest < 0)
                        continue;
                    var laneLength = Vector2.Distance(center, samples[nearest].Point);
                    candidates.Add(new FarmSiteCandidate
                    {
                        Lattice = b * latticeX + a,
                        Center = center,
                        Score = MeanYardSlope(context, center) + OpenFarmLaneScorePerMeter * laneLength,
                        Sample = nearest
                    });
                }
            }
        }

        private static void TryFarmCandidate(Context context, List<FarmRoadSample> samples,
            Dictionary<long, List<int>> buckets, FarmSiteCandidate candidate, List<int> skip)
        {
            skip.Clear();
            skip.Add(candidate.Sample);
            if (TryFarmFromSample(context, samples, candidate, candidate.Sample))
                return;
            for (var attempt = 0; attempt < OpenFarmLaneRetries; attempt++)
            {
                var index = FindNearestFarmSample(context, samples, buckets, candidate.Center,
                    context.Set.FarmLaneMaxMeters, skip);
                if (index < 0)
                    return;
                skip.Add(index);
                if (TryFarmFromSample(context, samples, candidate, index))
                    return;
            }
        }

        private static bool TryFarmFromSample(Context context, List<FarmRoadSample> samples,
            FarmSiteCandidate candidate, int index)
        {
            var sample = samples[index];
            var away = Normalize(candidate.Center - sample.Point);
            if (away.sqrMagnitude < 1e-6f)
                return false;
            return TryFarmAt(context, sample.Road, sample.Point, Perp(away), away, candidate.Center,
                candidate.Lattice);
        }

        private static int FindNearestFarmSample(Context context, List<FarmRoadSample> samples,
            Dictionary<long, List<int>> buckets, Vector2 point, float maxDistance, List<int> skip)
        {
            var radius = Mathf.CeilToInt(maxDistance / OpenFarmSampleBucketMeters) + 1;
            var bx = SampleBucketX(context, point.x);
            var bz = SampleBucketZ(context, point.y);
            var best = -1;
            var bestSq = maxDistance * maxDistance;
            for (var dz = -radius; dz <= radius; dz++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (!buckets.TryGetValue(SampleBucketKey(bx + dx, bz + dz), out var bucket))
                        continue;
                    foreach (var index in bucket)
                    {
                        if (skip != null && skip.Contains(index))
                            continue;
                        var distanceSq = (samples[index].Point - point).sqrMagnitude;
                        if (distanceSq > bestSq)
                            continue;
                        if (best < 0 || distanceSq < bestSq || (distanceSq == bestSq && index < best))
                        {
                            best = index;
                            bestSq = distanceSq;
                        }
                    }
                }
            }

            return best;
        }

        private static float MeanYardSlope(Context context, Vector2 center)
        {
            var extent = OpenFarmYardRadiusMeters;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((center.x - extent - context.In.OriginXZ.x) / context.Cell));
            var x1 = Mathf.Min(context.Cw - 1,
                Mathf.CeilToInt((center.x + extent - context.In.OriginXZ.x) / context.Cell));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((center.y - extent - context.In.OriginXZ.y) / context.Cell));
            var z1 = Mathf.Min(context.Ch - 1,
                Mathf.CeilToInt((center.y + extent - context.In.OriginXZ.y) / context.Cell));
            var limit = extent * extent;
            var sum = 0f;
            var count = 0;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * context.Cw + x;
                    if ((CellCenter(context, index) - center).sqrMagnitude > limit)
                        continue;
                    sum += context.Slope[index];
                    count++;
                }
            }

            return count > 0 ? sum / count : 90f;
        }

        private static int SampleBucketX(Context context, float worldX) =>
            Mathf.FloorToInt((worldX - context.In.OriginXZ.x) / OpenFarmSampleBucketMeters);

        private static int SampleBucketZ(Context context, float worldZ) =>
            Mathf.FloorToInt((worldZ - context.In.OriginXZ.y) / OpenFarmSampleBucketMeters);

        private static long SampleBucketKey(int x, int z) => ((long)x << 32) | (uint)z;
    }
}
