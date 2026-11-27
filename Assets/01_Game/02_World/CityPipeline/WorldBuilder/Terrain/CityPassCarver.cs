using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Brief 33 W1: carve a low-slope city pass between every pair of linked cities, on the planning
    ///     landform field, after <c>ReserveCityPads</c> and before <c>ErodeLandforms</c>.
    ///     <para>
    ///     WHY HERE: the existing range passes are chosen at stage 6, before any city exists, so they are
    ///     not between the cities the highway planner later links. Carving after the pads are reserved means
    ///     the corridor is pinned on the pads' own highway anchors; carving before erosion means the walls
    ///     are shaped by the same thermal process as the natural terrain.
    ///     </para>
    ///     <para>
    ///     NEVER RAISES: the design bed is an envelope with <c>maxFill = 0</c> and the cross-section writes
    ///     <c>ground - (ground - target) * weight</c>, so every written cell is at or below its previous
    ///     height. Pad cores/aprons, the ocean/coast band and (optional) water cells are never written.
    ///     </para>
    ///     <para>
    ///     Split into partials by responsibility: this file holds the report DTOs and the entry point,
    ///     <c>CityPassCarver.Path.cs</c> the corridor path + profile, and <c>CityPassCarver.Section.cs</c>
    ///     the cross-section carve.
    ///     </para>
    /// </summary>
    public static partial class CityPassCarver
    {
        /// <summary>Natural shaping (W2). The W1 build ships this false.</summary>
        public const bool EnableNaturalShaping = false;

        private const float WallBlendMeters = 120f;
        private const float MaxWallRunMeters = 620f;
        private const float StationSpacingMeters = 15f;
        private const int PathSmoothIterations = 8;
        private const float MaxDetourRatio = 2.2f;
        private const float SafeCellCoordinate = 1e9f;
        private const float SlopeWeight = 26f;
        private const float MinRemovalMeters = 0.25f;
        private const float MeanderAmplitudeMeters = 40f;
        private const float MeanderWavelengthMeters = 900f;

        public sealed class CorridorInfo
        {
            public int IndexA;
            public int IndexB;
            public bool Carved;
            public float LengthMeters;
            public float StraightMeters;
            public float DetourRatio;
            public float MaxCutMeters;
            public float FloorGradeDegrees;
            public float WallSlopeDegrees;
            public int InfeasibleStations;
            public string Note = string.Empty;

            // Carve payload.
            public Vector2[] Stations;
            public float[] Profile;
            public bool[] NoCarve;
            public float FloorHalfWidthMeters;
            public float WallTan;
        }

        public sealed class Report
        {
            public int LinkCount;
            public int CorridorCount;
            public int CarvedCells;
            public int LoweredCells;
            public double RemovedVolumeCubicMeters;
            public float MaxCutMeters;
            public float MaxWallSlopeDegrees;
            public float MaxFloorGradeDegrees;
            public float TotalLengthMeters;
            public float StraightLengthMeters;
            public int OrogenCoreCells;
            public int OrogenCoreLowered;
            public int SkippedBlockedCells;
            public int InfeasibleStations;
            public readonly List<CorridorInfo> Corridors = new();

            public float OrogenCoreShareLowered =>
                OrogenCoreCells > 0 ? (float)OrogenCoreLowered / OrogenCoreCells : 0f;
        }

        /// <summary>Carve every link the stage-7 plan can know. Returns null when passes are disabled.</summary>
        public static Report Carve(
            LandformField field,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WorldCitySite> sites,
            LandformProfile landforms,
            RoadNetworkSettings settings,
            int seed,
            IWorldTerrainQuery terrainQuery,
            OrogenPlan orogen,
            float seaLevelWorldY,
            bool[] waterMask = null)
        {
            if (field == null || landforms == null || settings == null || sites == null ||
                sites.Count < 2 || !landforms.EnableCityPasses)
                return null;

            var links = InterCityHighwayPlanner.BuildLinks(sites, settings, seed);
            var report = new Report { LinkCount = links.Count };
            if (links.Count == 0)
                return report;

            var blocked = BuildBlockedMask(field, pads, landforms, seaLevelWorldY);
            var coreMask = CountOrogenCore(field, orogen, report);
            var wallTan = Mathf.Tan(landforms.PassWallSlopeDegrees * Mathf.Deg2Rad);
            var floorHalf = landforms.PassFloorHalfWidthMeters;

            for (var l = 0; l < links.Count; l++)
            {
                var info = BuildCorridor(field, landforms, terrainQuery, sites,
                    links[l].IndexA, links[l].IndexB, l, seed);
                info.FloorHalfWidthMeters = floorHalf;
                info.WallTan = wallTan;
                report.Corridors.Add(info);
                report.TotalLengthMeters += info.LengthMeters;
                report.StraightLengthMeters += info.StraightMeters;
                report.InfeasibleStations += info.InfeasibleStations;
                if (!info.Carved)
                    continue;

                report.CorridorCount++;
                report.MaxFloorGradeDegrees = Mathf.Max(report.MaxFloorGradeDegrees, info.FloorGradeDegrees);
                report.MaxWallSlopeDegrees = Mathf.Max(report.MaxWallSlopeDegrees, info.WallSlopeDegrees);
                report.MaxCutMeters = Mathf.Max(report.MaxCutMeters, info.MaxCutMeters);
                report.CarvedCells += CarveCorridor(field, info, blocked, waterMask, report, coreMask);
            }

            return report;
        }

        /// <summary>Protected-cell mask: pad plateaus/aprons and the wet/coast band. Built once per carve.</summary>
        private static bool[] BuildBlockedMask(
            LandformField field,
            IReadOnlyList<CityFlattenPad> pads,
            LandformProfile landforms,
            float seaLevelWorldY)
        {
            var blocked = new bool[field.Width * field.Height];
            var coastBand = seaLevelWorldY +
                            Mathf.Max(landforms.OceanBeachMaxElevationMeters, 4f) + 2f;
            MarkCoastBand(field, blocked, coastBand);

            // The pad union is unchanged: each pad visits only its own raster rectangle instead of
            // being asked once for every cell in the field.
            if (pads == null)
                return blocked;
            for (var p = 0; p < pads.Count; p++)
                MarkPad(field, blocked, pads[p]);
            return blocked;
        }

        private static void MarkCoastBand(LandformField field, bool[] blocked, float coastBand)
        {
            var heights = field.WorldHeights;
            for (var z = 0; z < field.Height; z++)
            {
                var row = z * field.Width;
                for (var x = 0; x < field.Width; x++)
                    blocked[row + x] = heights[row + x] <= coastBand;
            }
        }

        private static void MarkPad(LandformField field, bool[] blocked, CityFlattenPad pad)
        {
            if (pad == null)
                return;

            var outer = pad.OuterBoundsXZ;
            if (!TryGetPadCellRect(field, outer,
                    out var x0, out var x1, out var z0, out var z1))
            {
                // Non-finite or out-of-range pad/field data is outside supported inputs; the
                // original Contains test still decides every cell, so the fallback stays exact.
                MarkPadRect(field, blocked, outer, 0, field.Width - 1, 0, field.Height - 1);
                return;
            }

            MarkPadRect(field, blocked, outer, x0, x1, z0, z1);
        }

        private static bool TryGetPadCellRect(
            LandformField field, Rect outer,
            out int x0, out int x1, out int z0, out int z1)
        {
            x0 = 0;
            x1 = 0;
            z0 = 0;
            z1 = 0;

            if (!IsFiniteRect(outer) || !IsFinite(field.CellSize) || field.CellSize <= 0f ||
                !IsFinite(field.OriginXZ))
                return false;

            var qx0 = (outer.xMin - field.OriginXZ.x) / field.CellSize;
            var qx1 = (outer.xMax - field.OriginXZ.x) / field.CellSize;
            var qz0 = (outer.yMin - field.OriginXZ.y) / field.CellSize;
            var qz1 = (outer.yMax - field.OriginXZ.y) / field.CellSize;
            if (!IsSafeCellCoordinate(qx0, qx1) || !IsSafeCellCoordinate(qz0, qz1))
                return false;

            CityPadCoreUtility.WorldToCellRect(field, outer, out x0, out x1, out z0, out z1);
            return true;
        }

        private static void MarkPadRect(
            LandformField field, bool[] blocked, Rect outer,
            int x0, int x1, int z0, int z1)
        {
            for (var z = z0; z <= z1; z++)
            {
                var row = z * field.Width;
                for (var x = x0; x <= x1; x++)
                {
                    if (outer.Contains(field.CellCenterXZ(x, z)))
                        blocked[row + x] = true;
                }
            }
        }

        private static bool[] CountOrogenCore(LandformField field, OrogenPlan orogen, Report report)
        {
            if (orogen == null || orogen.Ranges.Length == 0)
                return null;
            var core = new bool[field.Width * field.Height];
            // A range's core mask is Smooth01(1 - dist / halfWidth); it can exceed 0.5 only inside
            // halfWidth/2 of the range spine. One cell of margin makes the raster rectangle a safe
            // superset, so cells outside it are exactly the zero-mask cells.
            for (var r = 0; r < orogen.Ranges.Length; r++)
                MarkRange(field, core, orogen.Ranges[r], report);
            return core;
        }

        private static void MarkRange(
            LandformField field, bool[] core,
            InteriorLandformRelief.MountainRange range, Report report)
        {
            if (!TryGetRangeCellRect(field, range,
                    out var x0, out var x1, out var z0, out var z1))
            {
                // Non-finite range or field data is outside supported inputs. Scanning the whole
                // field keeps the original predicate authoritative, including NaN => not marked.
                x0 = 0;
                x1 = field.Width - 1;
                z0 = 0;
                z1 = field.Height - 1;
            }

            MarkRangeRect(field, core, range, report, x0, x1, z0, z1);
        }

        private static void MarkRangeRect(
            LandformField field, bool[] core,
            InteriorLandformRelief.MountainRange range, Report report,
            int x0, int x1, int z0, int z1)
        {
            for (var z = z0; z <= z1; z++)
            {
                var row = z * field.Width;
                for (var x = x0; x <= x1; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    InteriorLandformRelief.SampleRangeMasks(center.x, center.y, range,
                        out var coreValue, out _);
                    if (!(coreValue > 0.5f))
                        continue;
                    var index = row + x;
                    if (core[index])
                        continue;
                    core[index] = true;
                    report.OrogenCoreCells++;
                }
            }
        }

        private static bool TryGetRangeCellRect(
            LandformField field,
            InteriorLandformRelief.MountainRange range,
            out int x0, out int x1, out int z0, out int z1)
        {
            x0 = 0;
            x1 = 0;
            z0 = 0;
            z1 = 0;

            if (!HasFiniteRangeGeometry(field, range))
                return false;

            var halfWidth = Mathf.Max(60f, range.WidthMeters * 0.48f);
            var reach = halfWidth * 0.5f + field.CellSize;
            if (!IsFinite(reach))
                return false;

            var minWorldX = Mathf.Min(range.Start.x, Mathf.Min(range.Mid.x, range.End.x)) - reach;
            var maxWorldX = Mathf.Max(range.Start.x, Mathf.Max(range.Mid.x, range.End.x)) + reach;
            var minWorldZ = Mathf.Min(range.Start.y, Mathf.Min(range.Mid.y, range.End.y)) - reach;
            var maxWorldZ = Mathf.Max(range.Start.y, Mathf.Max(range.Mid.y, range.End.y)) + reach;
            if (!HasFiniteWorldBounds(minWorldX, maxWorldX, minWorldZ, maxWorldZ))
                return false;

            var qx0 = (minWorldX - field.OriginXZ.x) / field.CellSize;
            var qx1 = (maxWorldX - field.OriginXZ.x) / field.CellSize;
            var qz0 = (minWorldZ - field.OriginXZ.y) / field.CellSize;
            var qz1 = (maxWorldZ - field.OriginXZ.y) / field.CellSize;
            if (!IsSafeCellCoordinate(qx0, qx1) || !IsSafeCellCoordinate(qz0, qz1))
                return false;

            x0 = Mathf.Max(0, Mathf.FloorToInt(qx0));
            x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt(qx1));
            z0 = Mathf.Max(0, Mathf.FloorToInt(qz0));
            z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt(qz1));
            return true;
        }

        private static bool HasFiniteRangeGeometry(
            LandformField field, InteriorLandformRelief.MountainRange range) =>
            IsFinite(field.CellSize) && field.CellSize > 0f &&
            IsFinite(field.OriginXZ) &&
            IsFinite(range.Start) && IsFinite(range.Mid) && IsFinite(range.End) &&
            IsFinite(range.WidthMeters);

        private static bool HasFiniteWorldBounds(
            float minX, float maxX, float minZ, float maxZ) =>
            IsFinite(minX) && IsFinite(maxX) && IsFinite(minZ) && IsFinite(maxZ);

        private static bool IsSafeCellCoordinate(float min, float max) =>
            min > -SafeCellCoordinate && max < SafeCellCoordinate;

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFinite(Vector2 value) =>
            IsFinite(value.x) && IsFinite(value.y);

        private static bool IsFiniteRect(Rect rect) =>
            IsFinite(rect.xMin) && IsFinite(rect.xMax) &&
            IsFinite(rect.yMin) && IsFinite(rect.yMax);
    }
}
