using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float BuildingGapMeters = 4f;
        private const float BuildingYardReachMeters = 70f;
        private const float DiagonalStep = 0.70710678f;

        private static readonly float[] BuildingRingMeters = { 10f, 20f, 30f, 40f };

        // Axes first, then diagonals, at every ring radius.
        private static readonly Vector2[] BuildingRingDirections =
        {
            new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f),
            new Vector2(DiagonalStep, DiagonalStep), new Vector2(DiagonalStep, -DiagonalStep),
            new Vector2(-DiagonalStep, DiagonalStep), new Vector2(-DiagonalStep, -DiagonalStep)
        };

        private struct FarmRect
        {
            public float MinX;
            public float MaxX;
            public float MinZ;
            public float MaxZ;

            public bool Overlaps(FarmRect other) =>
                MinX < other.MaxX && other.MinX < MaxX && MinZ < other.MaxZ && other.MinZ < MaxZ;
        }

        private static bool TryPlaceBuilding(Context context, Vector2 center, Vector2 along, Vector2 away,
            string kind, float localX, float localZ, float width, float depth, List<FarmRect> placed,
            out CountrysideBuilding building)
        {
            if (TryBuildingAt(context, center, along, away, kind, localX, localZ, width, depth, placed,
                    out building))
                return true;
            foreach (var radius in BuildingRingMeters)
            {
                foreach (var direction in BuildingRingDirections)
                {
                    var step = direction * radius;
                    if (TryBuildingAt(context, center, along, away, kind, localX + step.x, localZ + step.y,
                            width, depth, placed, out building))
                        return true;
                }
            }

            building = null;
            return false;
        }

        private static bool TryBuildingAt(Context context, Vector2 center, Vector2 along, Vector2 away,
            string kind, float localX, float localZ, float width, float depth, List<FarmRect> placed,
            out CountrysideBuilding building)
        {
            building = null;
            if (localX * localX + localZ * localZ > BuildingYardReachMeters * BuildingYardReachMeters)
                return false;
            var rect = Footprint(localX, localZ, width, depth);
            foreach (var other in placed)
            {
                if (rect.Overlaps(other))
                    return false;
            }

            var candidate = MakeBuilding(center, along, away, kind, localX, localZ, width, depth);
            foreach (var corner in candidate.Corners)
            {
                if (!BuildCellOk(context, corner))
                    return false;
            }

            placed.Add(rect);
            building = candidate;
            return true;
        }

        private static FarmRect Footprint(float localX, float localZ, float width, float depth)
        {
            var halfWidth = width * 0.5f + BuildingGapMeters;
            var halfDepth = depth * 0.5f + BuildingGapMeters;
            return new FarmRect
            {
                MinX = localX - halfWidth,
                MaxX = localX + halfWidth,
                MinZ = localZ - halfDepth,
                MaxZ = localZ + halfDepth
            };
        }

        private static CountrysideBuilding MakeBuilding(Vector2 center, Vector2 along, Vector2 away, string kind,
            float localX, float localZ, float width, float depth)
        {
            var origin = center + along * localX + away * localZ;
            var halfWidth = width * 0.5f;
            var halfDepth = depth * 0.5f;
            return new CountrysideBuilding
            {
                Kind = kind,
                Corners = new[]
                {
                    origin - along * halfWidth - away * halfDepth,
                    origin + along * halfWidth - away * halfDepth,
                    origin + along * halfWidth + away * halfDepth,
                    origin - along * halfWidth + away * halfDepth
                }
            };
        }
    }
}
