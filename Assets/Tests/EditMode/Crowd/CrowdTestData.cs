using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>Shared fixtures for the pure crowd tests: roads, a + junction and walker tuning.</summary>
    internal static class CrowdTestData
    {
        public const float SidewalkWidthMeters = 5f;
        public const float CornerLinkRadiusMeters = 10f;

        public static RoadPolyline Road(int id, float widthMeters, params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = widthMeters,
                pointsXZ = new List<Vector2>(points)
            };
        }

        public static RoadPolyline StraightRoad(int id, float widthMeters, float lengthMeters)
        {
            return Road(id, widthMeters, new Vector2(0f, 0f), new Vector2(lengthMeters, 0f));
        }

        /// <summary>Four arms that all end at the origin: eight sidewalk ends meet at the junction.</summary>
        public static List<RoadPolyline> FourWayJunction()
        {
            return new List<RoadPolyline>
            {
                Road(10, 8f, new Vector2(20f, 0f), new Vector2(0f, 0f)),
                Road(11, 8f, new Vector2(-20f, 0f), new Vector2(0f, 0f)),
                Road(12, 8f, new Vector2(0f, 20f), new Vector2(0f, 0f)),
                Road(13, 8f, new Vector2(0f, -20f), new Vector2(0f, 0f))
            };
        }

        public static CivilianWalkSettings WalkSettings(float speedMetersPerSecond = 1f)
        {
            return new CivilianWalkSettings
            {
                SpeedMinMetersPerSecond = speedMetersPerSecond,
                SpeedMaxMetersPerSecond = speedMetersPerSecond,
                RunSpeedMinMetersPerSecond = 3f,
                RunSpeedMaxMetersPerSecond = 3.8f,
                AccelerationSeconds = 0.5f,
                IdlePauseChancePerSecond = 0f,
                IdlePauseMinSeconds = 2f,
                IdlePauseMaxSeconds = 6f,
                HeightSampleIntervalSeconds = 0.25f,
                SurfaceLiftMeters = 0.2f,
                TurnDegreesPerSecond = 360f
            };
        }
    }
}
