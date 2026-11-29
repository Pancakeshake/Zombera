// Minimal shims for Unity-side types that the linked sources reference but that are not part of the
// systems under test. Each shim keeps the real namespace, type name and the members the linked code
// actually touches. They are NOT compiled into Unity; this file only exists in the offline harness.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Environment
{
    /// <summary>
    ///     Shim for the real DayNightController (Assets/01_Game/.../Environment). DayNumber is read by the
    ///     gate's clock resolution and NormalizedTime (CurrentHour / 24) by the continuous progress rule.
    /// </summary>
    public class DayNightController : MonoBehaviour
    {
        public static DayNightController Instance { get; set; }

        public int DayNumber;

        /// <summary>Current hour / 24, the time-of-day fraction the spawn budget's progress reads.</summary>
        public float NormalizedTime;
    }
}

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Shim for the real sealed ScriptableObject RoadNetworkSettings. JunctionApproachUtility only reads
    ///     junctionStopLineOffsetMeters and ResolveWidthMeters(RoadClass).
    /// </summary>
    public sealed class RoadNetworkSettings
    {
        public float junctionStopLineOffsetMeters = 1.8f;

        public float ResolveWidthMeters(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => 14f,
                RoadClass.Arterial => 10f,
                _ => 6f
            };
        }
    }

    /// <summary>
    ///     Shim for the real CityPrefabRoadNetworkBuilder MonoBehaviour (22 KB plus 20 partials). Only the
    ///     cached-polyline surface consumed by TrafficNetworkSource is reproduced.
    /// </summary>
    public class CityPrefabRoadNetworkBuilder
    {
        public List<RoadPolyline> CachedPolylines { get; set; } = new List<RoadPolyline>();
    }
}
