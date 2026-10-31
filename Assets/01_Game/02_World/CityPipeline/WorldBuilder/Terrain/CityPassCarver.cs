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
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var index = field.Index(x, z);
                    blocked[index] = field.WorldHeights[index] <= coastBand ||
                                     IsInsidePad(pads, field.CellCenterXZ(x, z));
                }
            }

            return blocked;
        }

        private static bool IsInsidePad(IReadOnlyList<CityFlattenPad> pads, Vector2 center)
        {
            if (pads == null)
                return false;
            for (var p = 0; p < pads.Count; p++)
                if (pads[p] != null && pads[p].OuterBoundsXZ.Contains(center))
                    return true;
            return false;
        }

        private static bool[] CountOrogenCore(LandformField field, OrogenPlan orogen, Report report)
        {
            if (orogen == null || orogen.Ranges.Length == 0)
                return null;
            var core = new bool[field.Width * field.Height];
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    if (orogen.SampleOrogenCoreMask(center.x, center.y) > 0.5f)
                    {
                        report.OrogenCoreCells++;
                        core[field.Index(x, z)] = true;
                    }
                }
            }

            return core;
        }
    }
}
