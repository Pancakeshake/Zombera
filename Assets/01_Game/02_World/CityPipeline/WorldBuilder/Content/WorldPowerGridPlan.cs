using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Power station, town substations and the pylon lines that join them.</summary>
    public sealed class WorldPowerGridPlan
    {
        public static readonly WorldPowerGridPlan Empty = new(Array.Empty<RegionalSite>(),
            Array.Empty<WorldPowerLine>(), Array.Empty<string>());

        /// <summary>[0] = power station, then substations.</summary>
        public IReadOnlyList<RegionalSite> Nodes { get; }
        public IReadOnlyList<WorldPowerLine> Lines { get; }
        public IReadOnlyList<string> Omissions { get; }

        public WorldPowerGridPlan(IReadOnlyList<RegionalSite> nodes, IReadOnlyList<WorldPowerLine> lines,
            IReadOnlyList<string> omissions)
        {
            Nodes = nodes ?? Array.Empty<RegionalSite>();
            Lines = lines ?? Array.Empty<WorldPowerLine>();
            Omissions = omissions ?? Array.Empty<string>();
        }
    }

    public sealed class WorldPowerLine
    {
        public ulong FromSiteId { get; }
        public ulong ToSiteId { get; }

        /// <summary>x, ground y, z; the sites at either end are not included.</summary>
        public IReadOnlyList<Vector3> Pylons { get; }
        public float LengthMeters { get; }

        public WorldPowerLine(ulong fromSiteId, ulong toSiteId, IReadOnlyList<Vector3> pylons, float lengthMeters)
        {
            FromSiteId = fromSiteId;
            ToSiteId = toSiteId;
            Pylons = pylons ?? Array.Empty<Vector3>();
            LengthMeters = lengthMeters;
        }
    }
}
