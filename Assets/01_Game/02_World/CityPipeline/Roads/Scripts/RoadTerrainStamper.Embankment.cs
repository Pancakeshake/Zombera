using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The cell-wise bridge-ramp embankment pass: every heightmap cell in a ramp's reach is resolved from its
    ///     station on the stored profile, so two tiles sharing an edge get the same answer and no circle writes
    ///     over another.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ONE WRITER. The circle pass never writes a ramp cell: a highway keeps its alphamap-only path and a
    ///     non-highway corridor is overwritten here. The pass evaluates every ramp that reaches a cell and picks a
    ///     candidate by a stated rule (carriageway before side slope, then nearest centreline, then crossing id),
    ///     so there is no last-write-wins order to tune.
    ///     </para>
    ///     <para>
    ///     THE PROFILE IS THE ONLY HEIGHT SOURCE. It was sampled once from pre-stamp ground at stage 26 and is
    ///     carried on the crossing; this pass never reads a height it wrote as a target input. The natural ground
    ///     is read from the pre-stamp window for the side slope's toe and for the cut/fill direction, which is what
    ///     "out to where it meets pre-stamp ground" means.
    ///     </para>
    /// </remarks>
    public static partial class RoadTerrainStamper
    {
        /// <summary>
        ///     Extra lateral ground the side-slope envelope allows for natural ground that is not the centreline's.
        ///     A cut into a hillside needs more run than |crest - centreline natural| predicts; 10 m of rise at 1:2
        ///     is 20 m of extra run, and the actual toe still stops where it meets the cell's own ground.
        /// </summary>
        private const float RampLateralGroundMarginMeters = 10f;

        private sealed class RampEnd
        {
            public ulong CrossingId;
            public int RoadId;
            public RoadClass RoadClass;
            public bool Entry;
            public BridgeRampProfile Profile;
            public float CrestHalfWidth;
            public float Reach;
            public Rect BoundsXZ;
            public float[] CapPositive;
            public float[] CapNegative;
            public string[] CapPositiveBy;
            public string[] CapNegativeBy;
            public float WorstCappedSlopeDeg;
            public string WorstCap;
            public float WorstCapLateral;
            public int Written;

            public bool Highway => RoadClass == RoadClass.Highway;
        }

        private struct RampCandidate
        {
            public float TargetWorldY;
            public int Category;
            public float Score;
            public ulong CrossingId;
            public bool Entry;
            public bool Abutment;
            public bool Found;
        }

        /// <summary>True when this road carries a walked ramp; that opens its tile reach and the height buffer.</summary>
        private static bool HasWalkedRamp(RoadPolyline road, IReadOnlyList<WaterCrossing> crossings)
        {
            if (crossings == null)
                return false;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.RoadId != road.id)
                    continue;
                if (crossing.EntryRampProfile != null && crossing.EntryRampProfile.Walked)
                    return true;
                if (crossing.ExitRampProfile != null && crossing.ExitRampProfile.Walked)
                    return true;
            }

            return false;
        }

        /// <summary>Lateral reach of this road's widest walked embankment, or zero when it has none.</summary>
        private static float RampReachForRoad(
            RoadPolyline road,
            IReadOnlyList<WaterCrossing> crossings,
            RoadNetworkSettings settings)
        {
            if (crossings == null)
                return 0f;

            var slope = Mathf.Max(0.25f, settings.RampSideSlope);
            var toe = Mathf.Max(0f, settings.RampToeBlendMeters);
            var shoulder = Mathf.Max(0f, settings.terrainShoulderMeters);
            var reach = 0f;
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.RoadId != road.id)
                    continue;
                reach = Mathf.Max(reach, ReachOf(crossing.EntryRampProfile, shoulder, slope, toe));
                reach = Mathf.Max(reach, ReachOf(crossing.ExitRampProfile, shoulder, slope, toe));
            }

            return reach;
        }

        private static float ReachOf(BridgeRampProfile profile, float shoulder, float slope, float toe)
        {
            if (profile == null || !profile.Walked)
                return 0f;
            var crest = profile.CrestHalfWidth(shoulder);
            return crest + BridgeRampEmbankment.RequiredRunMeters(profile.MaxAbsRise + RampLateralGroundMarginMeters, slope) + toe;
        }

        /// <summary>Writes every ramp cell in the height window once, after the road circle pass.</summary>
        private static void StampRampEmbankments(
            float[,] heights, float[,] naturalHeights, Vector3 origin, Vector3 size,
            int heightRes, int heightStartX, int heightStartZ, RoadNetworkSettings settings,
            IReadOnlyList<WaterCrossing> crossings, RampEmbankmentGuard guard, bool[,] writtenMask)
        {
            var ends = CollectRampEnds(crossings, settings);
            if (ends.Count == 0 || heights == null)
                return;

            var rows = heights.GetLength(0);
            var cols = heights.GetLength(1);
            var relevant = CollectRelevantEnds(
                ends, origin, size, heightRes, heightStartX, heightStartZ, rows, cols,
                out var cellX0, out var cellX1, out var cellZ0, out var cellZ1);
            if (relevant.Count == 0)
                return;
            if (cellX1 < cellX0 || cellZ1 < cellZ0)
                return;

            var slope = Mathf.Max(0.25f, settings.RampSideSlope);
            var toe = Mathf.Max(0f, settings.RampToeBlendMeters);
            var shoulder = Mathf.Max(0f, settings.terrainShoulderMeters);
            for (var e = 0; e < relevant.Count; e++)
            {
                var end = relevant[e];
                RampStampCounters.MaxRampGrade = Mathf.Max(RampStampCounters.MaxRampGrade, end.Profile.MaxGrade);
                BuildCaps(end, guard);
            }

            for (var z = cellZ0; z <= cellZ1; z++)
            {
                for (var x = cellX0; x <= cellX1; x++)
                {
                    StampRampCell(
                        heights, naturalHeights, origin, size, heightRes, heightStartX, heightStartZ,
                        z, x, relevant, slope, toe, shoulder, guard, writtenMask);
                }
            }

            RampStampCounters.RampHeightWrites = RampStampCounters.EmbankmentWrites;
            NoteEndCounters(relevant);
        }

        /// <summary>Ends whose footprint overlaps this height window, and the cell window they cover.</summary>
        private static List<RampEnd> CollectRelevantEnds(
            List<RampEnd> ends, Vector3 origin, Vector3 size, int heightRes,
            int heightStartX, int heightStartZ, int rows, int cols,
            out int cellX0, out int cellX1, out int cellZ0, out int cellZ1)
        {
            var relevant = new List<RampEnd>(ends.Count);
            var minWorldX = float.MaxValue;
            var minWorldZ = float.MaxValue;
            var maxWorldX = float.MinValue;
            var maxWorldZ = float.MinValue;
            var terrainMaxX = origin.x + size.x;
            var terrainMaxZ = origin.z + size.z;
            for (var i = 0; i < ends.Count; i++)
            {
                var end = ends[i];
                if (end.BoundsXZ.xMax < origin.x || end.BoundsXZ.xMin > terrainMaxX ||
                    end.BoundsXZ.yMax < origin.z || end.BoundsXZ.yMin > terrainMaxZ)
                    continue;
                relevant.Add(end);
                minWorldX = Mathf.Min(minWorldX, end.BoundsXZ.xMin);
                minWorldZ = Mathf.Min(minWorldZ, end.BoundsXZ.yMin);
                maxWorldX = Mathf.Max(maxWorldX, end.BoundsXZ.xMax);
                maxWorldZ = Mathf.Max(maxWorldZ, end.BoundsXZ.yMax);
            }

            if (relevant.Count == 0)
            {
                cellX0 = cellX1 = cellZ0 = cellZ1 = 0;
                return relevant;
            }

            cellX0 = Mathf.Clamp(
                Mathf.FloorToInt((minWorldX - origin.x) / Mathf.Max(0.01f, size.x) * (heightRes - 1)) -
                heightStartX - 1, 0, cols - 1);
            cellX1 = Mathf.Clamp(
                Mathf.CeilToInt((maxWorldX - origin.x) / Mathf.Max(0.01f, size.x) * (heightRes - 1)) -
                heightStartX + 1, 0, cols - 1);
            cellZ0 = Mathf.Clamp(
                Mathf.FloorToInt((minWorldZ - origin.z) / Mathf.Max(0.01f, size.z) * (heightRes - 1)) -
                heightStartZ - 1, 0, rows - 1);
            cellZ1 = Mathf.Clamp(
                Mathf.CeilToInt((maxWorldZ - origin.z) / Mathf.Max(0.01f, size.z) * (heightRes - 1)) -
                heightStartZ + 1, 0, rows - 1);
            return relevant;
        }

        /// <summary>Resolves and writes one cell; the nearest-carriageway rule is in TryBestCandidate.</summary>
        private static void StampRampCell(
            float[,] heights, float[,] naturalHeights, Vector3 origin, Vector3 size, int heightRes,
            int heightStartX, int heightStartZ, int z, int x, List<RampEnd> relevant,
            float slope, float toe, float shoulder, RampEmbankmentGuard guard, bool[,] writtenMask)
        {
            var worldX = origin.x + (heightStartX + x) / (float)(heightRes - 1) * size.x;
            var worldZ = origin.z + (heightStartZ + z) / (float)(heightRes - 1) * size.z;
            var worldXZ = new Vector2(worldX, worldZ);
            var natural = naturalHeights != null
                ? naturalHeights[z, x] * size.y + origin.y
                : heights[z, x] * size.y + origin.y;
            RampStampCounters.EmbankmentCells++;
            if (!TryBestCandidate(relevant, worldXZ, natural, slope, toe, shoulder, guard, out var best))
                return;

            heights[z, x] = (best.TargetWorldY - origin.y) / Mathf.Max(0.01f, size.y);
            if (writtenMask != null)
                writtenMask[z, x] = true;
            RampStampCounters.EmbankmentWrites++;
            if (guard != null && guard.IsWater(worldXZ))
            {
                RampStampCounters.EmbankmentWaterWrites++;
                if (!best.Abutment)
                    RampStampCounters.EmbankmentChannelWaterWrites++;
            }

            var winner = FindEnd(relevant, best.CrossingId, best.Entry);
            if (winner == null)
                return;
            winner.Written++;
            winner.Profile.StampedCells++;
            if (winner.Highway)
                RampStampCounters.HighwayRampHeightWrites++;
        }

        /// <summary>Every ramp reaching the cell votes; see <see cref="Better"/> for the tie-break.</summary>
        private static bool TryBestCandidate(
            List<RampEnd> relevant, Vector2 worldXZ, float natural, float slope, float toe,
            float shoulder, RampEmbankmentGuard guard, out RampCandidate best)
        {
            best = default;
            for (var e = 0; e < relevant.Count; e++)
            {
                var end = relevant[e];
                if (!end.BoundsXZ.Contains(worldXZ))
                    continue;
                if (!TryCandidate(
                        end, worldXZ, natural, slope, toe, shoulder, guard, out var candidate))
                    continue;
                if (!best.Found || Better(candidate, best))
                    best = candidate;
            }

            return best.Found;
        }

        /// <summary>Per-end counters and the worst-cap summary, after the height loop.</summary>
        private static void NoteEndCounters(List<RampEnd> relevant)
        {
            for (var e = 0; e < relevant.Count; e++)
            {
                var end = relevant[e];
                if (end.Written > 0)
                    RampStampCounters.NoteStampedCrossing(end.CrossingId);
                if (string.IsNullOrEmpty(end.WorstCap))
                    continue;
                RampStampCounters.NoteCap(
                    $"{(end.Entry ? "entry" : "exit")} of {end.CrossingId:X}: cap {end.WorstCapLateral:F1} m " +
                    $"by {end.WorstCap}, slope {end.WorstCappedSlopeDeg:F1} deg");
                RampStampCounters.WorstSideSlopeDeg = Mathf.Max(
                    RampStampCounters.WorstSideSlopeDeg, end.WorstCappedSlopeDeg);
            }
        }

        private static List<RampEnd> CollectRampEnds(
            IReadOnlyList<WaterCrossing> crossings, RoadNetworkSettings settings)
        {
            var ends = new List<RampEnd>(16);
            var slope = Mathf.Max(0.25f, settings.RampSideSlope);
            var toe = Mathf.Max(0f, settings.RampToeBlendMeters);
            var shoulder = Mathf.Max(0f, settings.terrainShoulderMeters);
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                AddEnd(ends, crossing.EntryRampProfile, crossing.StableId, crossing.RoadId,
                    crossing.RoadClass, true, shoulder, slope, toe);
                AddEnd(ends, crossing.ExitRampProfile, crossing.StableId, crossing.RoadId,
                    crossing.RoadClass, false, shoulder, slope, toe);
            }

            return ends;
        }

        private static void AddEnd(
            List<RampEnd> ends,
            BridgeRampProfile profile,
            ulong crossingId,
            int roadId,
            RoadClass roadClass,
            bool entry,
            float shoulder,
            float slope,
            float toe)
        {
            if (profile == null || !profile.Walked)
                return;

            var crest = profile.CrestHalfWidth(shoulder);
            var reach = crest + BridgeRampEmbankment.RequiredRunMeters(
                profile.MaxAbsRise + RampLateralGroundMarginMeters, slope) + toe;
            var outer = profile.ApproachXZ + profile.OutwardXZ * profile.RampMeters;
            var minX = Mathf.Min(profile.ApproachXZ.x, outer.x) - reach;
            var maxX = Mathf.Max(profile.ApproachXZ.x, outer.x) + reach;
            var minZ = Mathf.Min(profile.ApproachXZ.y, outer.y) - reach;
            var maxZ = Mathf.Max(profile.ApproachXZ.y, outer.y) + reach;
            ends.Add(new RampEnd
            {
                CrossingId = crossingId,
                RoadId = roadId,
                RoadClass = roadClass,
                Entry = entry,
                Profile = profile,
                CrestHalfWidth = crest,
                Reach = reach,
                BoundsXZ = Rect.MinMaxRect(minX, minZ, maxX, maxZ)
            });
        }

        private static void BuildCaps(RampEnd end, RampEmbankmentGuard guard)
        {
            var key = (end.CrossingId, end.RoadId, end.Entry);
            if (guard != null && guard.CapMemo.TryGetValue(key, out var memo))
            {
                (end.CapPositive, end.CapNegative, end.CapPositiveBy, end.CapNegativeBy) = memo;
                return;
            }

            var step = Mathf.Max(1f, guard?.CapStepMeters ?? 2f);
            var count = Mathf.Max(1, Mathf.CeilToInt(end.Profile.RampMeters / step) + 1);
            end.CapPositive = new float[count];
            end.CapNegative = new float[count];
            end.CapPositiveBy = new string[count];
            end.CapNegativeBy = new string[count];
            var left = new Vector2(-end.Profile.OutwardXZ.y, end.Profile.OutwardXZ.x);
            for (var i = 0; i < count; i++)
            {
                var station = Mathf.Min(i * step, end.Profile.RampMeters);
                var centre = end.Profile.ApproachXZ + end.Profile.OutwardXZ * station;
                if (guard == null)
                {
                    end.CapPositive[i] = end.Reach;
                    end.CapNegative[i] = end.Reach;
                    continue;
                }

                guard.TryFindCap(centre, left, end.CrestHalfWidth, end.Reach, end.RoadId,
                    out var positive, out var positiveBy);
                guard.TryFindCap(centre, -left, end.CrestHalfWidth, end.Reach, end.RoadId,
                    out var negative, out var negativeBy);
                end.CapPositive[i] = Mathf.Max(end.CrestHalfWidth, positive);
                end.CapNegative[i] = Mathf.Max(end.CrestHalfWidth, negative);
                end.CapPositiveBy[i] = positiveBy;
                end.CapNegativeBy[i] = negativeBy;
            }

            if (guard != null)
                guard.CapMemo[key] = (end.CapPositive, end.CapNegative, end.CapPositiveBy, end.CapNegativeBy);
        }

        private static bool TryCandidate(
            RampEnd end,
            Vector2 worldXZ,
            float naturalWorldY,
            float slope,
            float toe,
            float shoulder,
            RampEmbankmentGuard guard,
            out RampCandidate candidate)
        {
            candidate = default;
            var profile = end.Profile;
            profile.Project(worldXZ, out var station, out var lateralSigned);
            if (station < -BridgeRampProfile.JointMarginMeters || station > profile.RampMeters)
                return false;
            var sampleStation = Mathf.Clamp(station, 0f, profile.RampMeters);

            var lateral = Mathf.Abs(lateralSigned);
            if (lateral > end.Reach)
                return false;

            var step = Mathf.Max(1f, guard?.CapStepMeters ?? 2f);
            var index = Mathf.Clamp(Mathf.RoundToInt(sampleStation / step), 0, end.CapPositive.Length - 1);
            var cap = lateralSigned >= 0f ? end.CapPositive[index] : end.CapNegative[index];
            var capBy = lateralSigned >= 0f ? end.CapPositiveBy[index] : end.CapNegativeBy[index];
            if (lateral > cap + 0.01f)
                return false;

            var crest = profile.CrestHalfWidth(shoulder);
            // The abutment is allowed to sit in the waterline for the joint margin; every cell beyond it keeps
            // the water claim, so the embankment cannot turn channel or sea into land. This is the narrow
            // exception the bridge foundation needs, not a general licence to fill water.
            var abutment = sampleStation <= BridgeRampProfile.JointMarginMeters;
            if (guard != null && guard.IsProtected(worldXZ, end.RoadId, includeWater: !abutment, out _))
            {
                RampStampCounters.EmbankmentProtected++;
                return false;
            }

            var crestWorldY = profile.TargetAt(sampleStation);
            RampStampCounters.RampCalls++;
            if (lateral <= crest)
            {
                RampStampCounters.RampHits++;
                candidate = new RampCandidate
                {
                    TargetWorldY = crestWorldY,
                    Category = 0,
                    Score = lateral / Mathf.Max(0.5f, crest),
                    CrossingId = end.CrossingId,
                    Entry = end.Entry,
                    Abutment = abutment,
                    Found = true
                };
                return true;
            }

            if (cap <= crest + 0.01f)
                return false;
            if (!BridgeRampEmbankment.TryResolveHeight(
                    crestWorldY, naturalWorldY, lateral, crest, slope, cap, toe, out var height))
                return false;

            NoteCappedSlope(end, profile, crest, crestWorldY, naturalWorldY, slope, cap, capBy);

            candidate = new RampCandidate
            {
                TargetWorldY = height,
                Category = 1,
                Score = lateral / Mathf.Max(0.5f, crest),
                CrossingId = end.CrossingId,
                Entry = end.Entry,
                Abutment = abutment,
                Found = true
            };
            return true;
        }

        /// <summary>Records the steepest side slope the guard's cap actually forces, end and profile.</summary>
        private static void NoteCappedSlope(
            RampEnd end, BridgeRampProfile profile, float crest, float crestWorldY,
            float naturalWorldY, float slope, float cap, string capBy)
        {
            var available = cap - crest;
            var needed = BridgeRampEmbankment.RequiredRunMeters(crestWorldY - naturalWorldY, slope);
            if (available + 0.01f >= needed)
                return;

            var degrees = BridgeRampEmbankment.CappedSlopeDegrees(crestWorldY, naturalWorldY, available);
            if (degrees > end.WorstCappedSlopeDeg)
            {
                end.WorstCappedSlopeDeg = degrees;
                end.WorstCap = string.IsNullOrEmpty(capBy) ? "the reach envelope" : capBy;
                end.WorstCapLateral = cap;
            }

            if (degrees > profile.StampedWorstCapSlopeDeg)
            {
                profile.StampedWorstCapSlopeDeg = degrees;
                profile.StampedWorstCap = string.IsNullOrEmpty(capBy) ? "the reach envelope" : capBy;
                profile.StampedWorstCapLateral = cap;
            }
        }

        private static bool Better(RampCandidate candidate, RampCandidate best)
        {
            if (candidate.Category != best.Category)
                return candidate.Category < best.Category;
            if (!Mathf.Approximately(candidate.Score, best.Score))
                return candidate.Score < best.Score;
            if (candidate.CrossingId != best.CrossingId)
                return candidate.CrossingId < best.CrossingId;
            return !candidate.Entry && best.Entry;
        }

        private static RampEnd FindEnd(List<RampEnd> ends, ulong crossingId, bool entry)
        {
            for (var i = 0; i < ends.Count; i++)
            {
                if (ends[i].CrossingId == crossingId && ends[i].Entry == entry)
                    return ends[i];
            }

            return null;
        }
    }
}
