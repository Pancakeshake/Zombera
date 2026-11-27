using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>One deep-water node of the regional sea-lane graph.</summary>
    public sealed class SeaLanePort
    {
        public ulong Id;
        public string Name;
        public bool Major;
        public Vector2 CenterXZ;
        public Vector2 BerthXZ;
        public Vector2 AnchorXZ;
        public float AnchorOffsetMeters;
        public bool HasApproach;
    }

    /// <summary>A scheduled ferry or cargo run between two <see cref="SeaLanePort" /> anchors.</summary>
    public sealed class RegionalBoatRoute
    {
        public ulong Id;
        public ulong FromPortId;
        public ulong ToPortId;
        public string FromName;
        public string ToName;
        public string Kind;
        public Vector2[] WaterPath = Array.Empty<Vector2>();
        public float LengthMeters;
        public int DurationMinutes;
        public int IntervalMinutes;
        public int FirstDepartureMinute;
        public int DepartureCount;
        public int LaneSamples;
        public int LandSamples;
        public int ShallowSamples;
    }

    /// <summary>Whole planned graph; published through <see cref="SeaLaneRegistry" /> for boat runtime.</summary>
    public sealed class SeaLanePlan
    {
        public int Seed;
        public IReadOnlyList<SeaLanePort> Ports = Array.Empty<SeaLanePort>();
        public IReadOnlyList<RegionalBoatRoute> Routes = Array.Empty<RegionalBoatRoute>();
        public IReadOnlyList<string> ExcludedPorts = Array.Empty<string>();

        public SeaLanePlan(int seed)
        {
            Seed = seed;
        }

        public SeaLanePlan(int seed, IReadOnlyList<SeaLanePort> ports, IReadOnlyList<RegionalBoatRoute> routes,
            IReadOnlyList<string> excludedPorts)
        {
            Seed = seed;
            Ports = ports ?? Array.Empty<SeaLanePort>();
            Routes = routes ?? Array.Empty<RegionalBoatRoute>();
            ExcludedPorts = excludedPorts ?? Array.Empty<string>();
        }
    }

    /// <summary>Latest planned sea-lane graph for regional boats.</summary>
    public static class SeaLaneRegistry
    {
        public static SeaLanePlan Current { get; private set; }

        public static void Set(SeaLanePlan plan) => Current = plan;

        public static void Clear() => Current = null;
    }
}
