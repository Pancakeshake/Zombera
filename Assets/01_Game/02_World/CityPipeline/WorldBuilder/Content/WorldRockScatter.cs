using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>One rock instance: the kit piece, its role, and the world transform live or the harness applies.</summary>
    public readonly struct RockPlacement
    {
        public readonly string Piece;
        public readonly string Role;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float YawDegrees;
        public readonly float Scale;

        public RockPlacement(string piece, string role, float x, float y, float z, float yawDegrees, float scale)
        {
            Piece = piece;
            Role = role;
            X = x;
            Y = y;
            Z = z;
            YawDegrees = yawDegrees;
            Scale = scale;
        }
    }

    /// <summary>
    ///     Pure inland-rock scatter shared by the live placer and the offline harness. Terrain is read from
    ///     the planning fields only; nothing here touches Unity terrain or scene objects.
    /// </summary>
    public static partial class WorldRockScatter
    {
        private const float GridMeters = 40f;
        private const float MaxSlopeDegrees = 48f;
        private const float MinElevationAboveSea = 8f;
        private const float WaterClearanceMeters = 30f;
        private const float CoastBandMeters = 150f;
        private const float TpiRadiusMeters = 48f;
        private const float DownhillProbeMeters = 4f;
        private const float SteepAboveNearMeters = 16f;
        private const float SteepAboveFarMeters = 32f;
        private const float DiagonalStep = 1.41421356f;
        private const float FarDistance = 1e6f;

        private sealed class PlanContext
        {
            public WorldBuildArtifacts Artifacts;
            public LandformField Landforms;
            public BiomeField Biomes;
            public HydrologyPlan Hydrology;
            public ForestDensityField Forest;
            public bool[] CoastMask;
            public float SeaLevel;
        }

        public static RockPlacement[] Plan(
            WorldBuildArtifacts artifacts,
            ForestDensityField forest,
            int seed,
            int profileVersion,
            float seaLevelWorldY,
            Rect bounds)
        {
            if (artifacts?.Landforms == null || artifacts.Biomes == null || artifacts.Hydrology == null)
                return Array.Empty<RockPlacement>();

            var grid = ClipBounds(bounds, artifacts.Landforms);
            if (grid.width <= 0f || grid.height <= 0f)
                return Array.Empty<RockPlacement>();

            var context = new PlanContext
            {
                Artifacts = artifacts,
                Landforms = artifacts.Landforms,
                Biomes = artifacts.Biomes,
                Hydrology = artifacts.Hydrology,
                Forest = forest,
                CoastMask = BuildCoastMask(artifacts.Hydrology),
                SeaLevel = seaLevelWorldY
            };
            var rng = new DeterministicRng(WorldSubsystemSeeds.Derive(seed, profileVersion, "nature-rocks"));
            var columns = Mathf.Max(1, Mathf.CeilToInt(grid.width / GridMeters));
            var rows = Mathf.Max(1, Mathf.CeilToInt(grid.height / GridMeters));
            var placements = new List<RockPlacement>(columns * rows / 8);

            for (var z = 0; z < rows; z++)
            {
                for (var x = 0; x < columns; x++)
                {
                    // Six draws every cell, before any rejection, so a skipped cell cannot shift later cells.
                    var jx = rng.NextFloat01();
                    var jz = rng.NextFloat01();
                    var roll = rng.NextFloat01();
                    var pick = rng.NextFloat01();
                    var yaw = rng.NextFloat01();
                    var scale = rng.NextFloat01();
                    var point = new Vector2(
                        Mathf.Min(grid.xMin + (x + jx) * GridMeters, grid.xMax),
                        Mathf.Min(grid.yMin + (z + jz) * GridMeters, grid.yMax));
                    if (TryPlace(context, point, roll, pick, yaw, scale, out var placement))
                        placements.Add(placement);
                }
            }

            return placements.ToArray();
        }

        private static bool TryPlace(
            PlanContext context,
            Vector2 point,
            float roll,
            float pick,
            float yaw,
            float scale,
            out RockPlacement placement)
        {
            placement = default;
            LandformFieldSampling.SampleElevAndSlopeBilinear(
                context.Landforms, point.x, point.y, out var elev, out var slope);
            if (IsRejected(context, point, elev, slope, out var biome))
                return false;

            var down = DownhillDirection(context.Landforms, point);
            var tpi = elev - MeanRingHeight(context.Landforms, point);
            var steepAbove = SteepAbove(context.Landforms, point, -down);
            if (!TrySelectRole(slope, tpi, steepAbove, elev - context.SeaLevel, out var role, out var chance))
                return false;
            if (roll >= Mathf.Min(1f, chance * BiomeFactor(biome)))
                return false;

            placement = new RockPlacement(
                PickPiece(role, pick, tpi),
                RoleName(role),
                point.x,
                elev,
                point.y,
                PlacementYaw(role, down, yaw),
                Mathf.Lerp(0.8f, 1.25f, scale));
            return true;
        }

        private static bool IsRejected(
            PlanContext context,
            Vector2 point,
            float elev,
            float slope,
            out string biome)
        {
            biome = null;
            if (slope >= MaxSlopeDegrees)
                return true;
            if (elev - context.SeaLevel < MinElevationAboveSea)
                return true;
            if (!TryHydrologyCell(context.Hydrology, point, out var cell))
                return true;
            if (IsWaterRejected(context.Hydrology, cell))
                return true;
            if (context.CoastMask[cell])
                return true;
            if (!context.Biomes.TryGetDominantStableId(cell, out biome) || BiomeFactor(biome) <= 0f)
                return true;
            if (context.Forest != null && IsForestBlocked(context.Forest, point))
                return true;
            return CityExclusionBounds.ContainsAny(context.Artifacts.Sites, point);
        }

        private static bool IsWaterRejected(HydrologyPlan hydrology, int cell)
        {
            if (hydrology.WaterClass != null && cell < hydrology.WaterClass.Length &&
                hydrology.WaterClass[cell] != WorldWaterClass.None)
                return true;
            return hydrology.DistanceToWaterMeters != null &&
                   cell < hydrology.DistanceToWaterMeters.Length &&
                   hydrology.DistanceToWaterMeters[cell] < WaterClearanceMeters;
        }

        private static bool IsForestBlocked(ForestDensityField forest, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - forest.OriginXZ.x) / forest.CellSizeMeters);
            var z = Mathf.FloorToInt((point.y - forest.OriginXZ.y) / forest.CellSizeMeters);
            if (x < 0 || z < 0 || x >= forest.Width || z >= forest.Height)
                return false;
            var cell = z * forest.Width + x;
            return Masked(forest.WaterCells, cell) || Masked(forest.RoadCells, cell) || Masked(forest.PadCells, cell);
        }

        private static bool Masked(bool[] mask, int cell) =>
            mask != null && cell < mask.Length && mask[cell];

        private static bool TryHydrologyCell(HydrologyPlan hydrology, Vector2 point, out int cell)
        {
            cell = -1;
            var x = Mathf.FloorToInt((point.x - hydrology.OriginXZ.x) / hydrology.CellSizeMeters);
            var z = Mathf.FloorToInt((point.y - hydrology.OriginXZ.y) / hydrology.CellSizeMeters);
            if (x < 0 || z < 0 || x >= hydrology.Width || z >= hydrology.Height)
                return false;
            cell = z * hydrology.Width + x;
            return true;
        }

        private static bool[] BuildCoastMask(HydrologyPlan hydrology)
        {
            var count = hydrology.Width * hydrology.Height;
            var mask = new bool[count];
            if (hydrology.WaterClass == null || hydrology.WaterClass.Length < count)
                return mask;

            var distance = new float[count];
            for (var i = 0; i < count; i++)
                distance[i] = hydrology.WaterClass[i] == WorldWaterClass.Ocean ? 0f : FarDistance;
            ChamferForward(distance, hydrology.Width, hydrology.Height, hydrology.CellSizeMeters);
            ChamferBackward(distance, hydrology.Width, hydrology.Height, hydrology.CellSizeMeters);
            for (var i = 0; i < count; i++)
                mask[i] = distance[i] < CoastBandMeters;
            return mask;
        }

        private static void ChamferForward(float[] distance, int width, int height, float cell)
        {
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = z * width + x;
                    distance[i] = MinForward(distance, width, x, z, cell);
                }
            }
        }

        private static float MinForward(float[] distance, int width, int x, int z, float cell)
        {
            var i = z * width + x;
            var value = distance[i];
            if (x > 0)
                value = Mathf.Min(value, distance[i - 1] + cell);
            if (z > 0)
            {
                value = Mathf.Min(value, distance[i - width] + cell);
                if (x > 0)
                    value = Mathf.Min(value, distance[i - width - 1] + cell * DiagonalStep);
                if (x + 1 < width)
                    value = Mathf.Min(value, distance[i - width + 1] + cell * DiagonalStep);
            }

            return value;
        }

        private static void ChamferBackward(float[] distance, int width, int height, float cell)
        {
            for (var z = height - 1; z >= 0; z--)
            {
                for (var x = width - 1; x >= 0; x--)
                {
                    var i = z * width + x;
                    distance[i] = MinBackward(distance, width, height, x, z, cell);
                }
            }
        }

        private static float MinBackward(float[] distance, int width, int height, int x, int z, float cell)
        {
            var i = z * width + x;
            var value = distance[i];
            if (x + 1 < width)
                value = Mathf.Min(value, distance[i + 1] + cell);
            if (z + 1 < height)
            {
                value = Mathf.Min(value, distance[i + width] + cell);
                if (x + 1 < width)
                    value = Mathf.Min(value, distance[i + width + 1] + cell * DiagonalStep);
                if (x > 0)
                    value = Mathf.Min(value, distance[i + width - 1] + cell * DiagonalStep);
            }

            return value;
        }

        private static float MeanRingHeight(LandformField field, Vector2 point)
        {
            var sum = 0f;
            for (var i = 0; i < 8; i++)
            {
                var angle = i * Mathf.PI * 0.25f;
                sum += LandformFieldSampling.SampleBilinear(
                    field,
                    point.x + Mathf.Cos(angle) * TpiRadiusMeters,
                    point.y + Mathf.Sin(angle) * TpiRadiusMeters);
            }

            return sum / 8f;
        }

        private static Vector2 DownhillDirection(LandformField field, Vector2 point)
        {
            const float span = DownhillProbeMeters * 2f;
            var dx = (LandformFieldSampling.SampleBilinear(field, point.x + DownhillProbeMeters, point.y) -
                      LandformFieldSampling.SampleBilinear(field, point.x - DownhillProbeMeters, point.y)) / span;
            var dz = (LandformFieldSampling.SampleBilinear(field, point.x, point.y + DownhillProbeMeters) -
                      LandformFieldSampling.SampleBilinear(field, point.x, point.y - DownhillProbeMeters)) / span;
            var down = new Vector2(-dx, -dz);
            return down.sqrMagnitude > 1e-12f ? down.normalized : Vector2.zero;
        }

        private static float SteepAbove(LandformField field, Vector2 point, Vector2 up)
        {
            var near = LandformFieldSampling.EstimateSlopeDegreesBilinear(
                field, point.x + up.x * SteepAboveNearMeters, point.y + up.y * SteepAboveNearMeters);
            var far = LandformFieldSampling.EstimateSlopeDegreesBilinear(
                field, point.x + up.x * SteepAboveFarMeters, point.y + up.y * SteepAboveFarMeters);
            return Mathf.Max(near, far);
        }

        private static bool TrySelectRole(
            float slope,
            float tpi,
            float steepAbove,
            float elevAboveSea,
            out RockRole role,
            out float chance)
        {
            role = default;
            chance = 0f;
            var alt = AltitudeFactor(elevAboveSea);
            if (steepAbove >= 40f && slope >= 12f && slope < 40f)
            {
                role = RockRole.ScreePatch;
                chance = 0.55f;
                return true;
            }

            if (tpi >= 10f && slope >= 25f && slope < 48f)
            {
                role = RockRole.Pinnacle;
                chance = 0.12f;
                return true;
            }

            if (tpi >= 6f && slope < 30f)
            {
                role = RockRole.Outcrop;
                chance = 0.35f;
                return true;
            }

            if (slope >= 10f && slope < 40f)
            {
                role = RockRole.BoulderXl;
                chance = 0.03f * alt;
                return true;
            }

            if (slope < 10f)
            {
                role = RockRole.GroundSlab;
                chance = 0.015f * alt;
                return true;
            }

            return false;
        }

        private static float AltitudeFactor(float elevAboveSea) =>
            0.2f + 0.8f * Mathf.Clamp01((elevAboveSea - 20f) / 250f);

        private static float BiomeFactor(string biome)
        {
            if (biome == WorldBiomeIds.Mountains)
                return 1.5f;
            if (biome == WorldBiomeIds.Hills)
                return 1.2f;
            if (biome == WorldBiomeIds.Plains)
                return 0.6f;
            if (biome == WorldBiomeIds.Forest)
                return 0.5f;
            return biome == WorldBiomeIds.Scrubland ? 1f : 0f;
        }

        private static float PlacementYaw(RockRole role, Vector2 down, float yaw)
        {
            var degrees = role == RockRole.ScreePatch
                ? Mathf.Atan2(down.x, down.y) * Mathf.Rad2Deg + (yaw - 0.5f) * 20f
                : yaw * 360f;
            return Mathf.Repeat(degrees, 360f);
        }

        private static Rect ClipBounds(Rect bounds, LandformField field)
        {
            var extent = new Rect(
                field.OriginXZ.x,
                field.OriginXZ.y,
                field.Width * field.CellSize,
                field.Height * field.CellSize);
            var xMin = Mathf.Max(bounds.xMin, extent.xMin);
            var zMin = Mathf.Max(bounds.yMin, extent.yMin);
            var xMax = Mathf.Min(bounds.xMax, extent.xMax);
            var zMax = Mathf.Min(bounds.yMax, extent.yMax);
            return xMax <= xMin || zMax <= zMin ? default : Rect.MinMaxRect(xMin, zMin, xMax, zMax);
        }
    }
}
