using System;

namespace Zombera.World.Population
{
    /// <summary>One city's tier census for one zone update, already split by what may be spawned later.</summary>
    public readonly struct PopulationZoneReport
    {
        public readonly int CityIndex;
        public readonly int T0Civilians;
        public readonly int T1Proxies;
        public readonly int T2Civilians;
        public readonly int T2Zombies;
        public readonly int RequestedSpawns;
        public readonly int RequestedDespawns;
        public readonly float OutbreakProgress;

        public PopulationZoneReport(int cityIndex, int t0Civilians, int t1Proxies, int t2Civilians, int t2Zombies,
            int requestedSpawns, int requestedDespawns, float outbreakProgress = 0f)
        {
            CityIndex = cityIndex;
            T0Civilians = t0Civilians;
            T1Proxies = t1Proxies;
            T2Civilians = t2Civilians;
            T2Zombies = t2Zombies;
            RequestedSpawns = requestedSpawns;
            RequestedDespawns = requestedDespawns;
            OutbreakProgress = outbreakProgress;
        }
    }

    /// <summary>Aggregate ladder count, the shape the probe and the debug HUD report.</summary>
    public readonly struct PopulationTierCounts
    {
        public readonly int T0;
        public readonly int T1;
        public readonly int T2Civilians;
        public readonly int T2Zombies;

        public PopulationTierCounts(int t0, int t1, int t2Civilians, int t2Zombies)
        {
            T0 = t0;
            T1 = t1;
            T2Civilians = t2Civilians;
            T2Zombies = t2Zombies;
        }

        public int Total => T0 + T1 + T2Civilians + T2Zombies;
    }

    /// <summary>
    ///     Consumer seam for <see cref="MaterializationZones" /> decisions. <c>LoggingPopulationMaterializer</c>
    ///     keeps counts only; <c>CrowdPopulationMaterializer</c> drives the crowd/traffic seams and the T1 proxy
    ///     renderer through <see cref="MaterializationPlanner" />, so the data layer never spawns by itself.
    /// </summary>
    public interface IPopulationMaterializer : IDisposable
    {
        /// <summary>The aggregate ladder after the last <see cref="EndUpdate" />.</summary>
        PopulationTierCounts TierCounts { get; }

        /// <summary>Called once before the cities of one zone update are submitted.</summary>
        void BeginUpdate(in PopulationUpdateContext context);

        /// <summary>Called once per city with its tier counts and the spawns/despawns requested this update.</summary>
        void Apply(in PopulationZoneReport report);

        /// <summary>Called after the last city. Implementations may log or flush here.</summary>
        void EndUpdate();
    }
}
