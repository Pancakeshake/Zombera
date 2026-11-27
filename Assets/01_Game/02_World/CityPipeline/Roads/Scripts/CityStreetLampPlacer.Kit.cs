// CityStreetLampPlacer kit: which street-furniture kit lamp a slot takes, its uniform scale, and the road class
// that sets the slot spacing (main roads at the settings spacing, local streets wider).
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    public static partial class CityStreetLampPlacer
    {
        public const string ArmLamp = "SM_CurvedArmStreetLamp";
        public const string GlobeLamp = "SM_GlobeStreetLamp";

        // Local streets light at 4/3 of the main-road spacing (30 m -> 40 m).
        private const float LocalSpacingFactor = 4f / 3f;

        /// <summary>Globe lamps in the city core, arm lamps everywhere else.</summary>
        public static string KitLamp(CityDistrictType district) => district == CityDistrictType.CityCore ? GlobeLamp : ArmLamp;

        /// <summary>Uniform place_scale from the street-furniture kit manifest (A:/ZomberaTemp/street-furniture-kit).</summary>
        public static float KitScale(string kitLamp) => kitLamp == GlobeLamp ? 1.5432f : 2.869f;

        // The class of the road nearest a point just off the edge: the street that edge faces.
        private static RoadClass FacingRoadClass(Vector2 point, IReadOnlyList<RoadPolyline> roads)
        {
            var best = float.MaxValue;
            var road = RoadClass.Local;
            for (var r = 0; r < (roads?.Count ?? 0); r++)
            {
                var distance = DistanceToRoad(point, roads[r]);
                if (distance >= best)
                    continue;
                best = distance;
                road = roads[r].roadClass;
            }
            return road;
        }

        private static float DistanceToRoad(Vector2 point, RoadPolyline road)
        {
            if (road?.pointsXZ == null)
                return float.MaxValue;
            var best = float.MaxValue;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                Vector2 a = road.pointsXZ[i - 1], ab = road.pointsXZ[i] - a;
                var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / Mathf.Max(0.0001f, Vector2.Dot(ab, ab)));
                best = Mathf.Min(best, Vector2.Distance(point, a + t * ab));
            }
            return best;
        }
    }
}
