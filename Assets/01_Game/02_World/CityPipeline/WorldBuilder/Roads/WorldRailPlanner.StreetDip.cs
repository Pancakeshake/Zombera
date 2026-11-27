using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // P14 R18: where a town street crosses the rail above it, the rail dips to bridge clearance so the street can bridge over it.
    public static partial class WorldRailPlanner
    {
        public const float RailStreetClearanceMeters = 6f;   // street surface to rail top under a street bridge
        public const float LevelCrossingMaxStepMeters = 1f;  // a smaller street-to-rail step stays a level crossing
        public const float RailStreetRampGrade = 0.025f;     // dip ramps; the rail grade check allows 3%

        // Returns the centreline heights with a dip under each street crossing. crossings: inclusive vertex ranges where the rail
        // runs under a street cell, with that street's surface height. A crossing whose step (StreetY - lowest rail y in the range)
        // is below LevelCrossingMaxStepMeters, or that already has clearance, or whose target (StreetY - clearance) is below floorY,
        // is left alone. Otherwise every vertex gets y' = min(y, target + RailStreetRampGrade * d), d = distance along the
        // centreline (sum of XZ segment lengths) from the vertex to the nearest vertex of the range (0 inside it).
        public static float[] DipUnderStreets(IReadOnlyList<Vector3> centerline,
            IReadOnlyList<(int First, int Last, float StreetY)> crossings, float floorY)
        {
            if (centerline == null || centerline.Count == 0)
                return new float[0];

            var count = centerline.Count;
            var result = new float[count];
            var chainage = new float[count];
            for (var i = 0; i < count; i++)
            {
                result[i] = centerline[i].y;
                if (i > 0)
                {
                    var dx = centerline[i].x - centerline[i - 1].x;
                    var dz = centerline[i].z - centerline[i - 1].z;
                    chainage[i] = chainage[i - 1] + Mathf.Sqrt(dx * dx + dz * dz);
                }
            }

            if (crossings == null)
                return result;

            foreach (var crossing in crossings)
            {
                var lowestRailY = float.MaxValue;
                for (var i = crossing.First; i <= crossing.Last && i < count; i++)
                    lowestRailY = Mathf.Min(lowestRailY, centerline[i].y);
                if (!IsStreetDipCrossing(crossing.StreetY, lowestRailY, floorY))
                    continue;

                var target = crossing.StreetY - RailStreetClearanceMeters;
                for (var i = 0; i < count; i++)
                {
                    var d = i < crossing.First
                        ? chainage[crossing.First] - chainage[i]
                        : i > crossing.Last ? chainage[i] - chainage[crossing.Last] : 0f;
                    result[i] = Mathf.Min(result[i], target + RailStreetRampGrade * d);
                }
            }

            return result;
        }

        public static bool IsStreetDipCrossing(float streetY, float lowestRailY, float floorY)
        {
            var step = streetY - lowestRailY;
            if (step < LevelCrossingMaxStepMeters || step >= RailStreetClearanceMeters)
                return false;
            return streetY - RailStreetClearanceMeters >= floorY;
        }
    }
}
