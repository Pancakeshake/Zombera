using System;
using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Phase-1 materialiser: keeps the tier census and the requested spawn/despawn counts, spawns nothing.
    ///     It is the seam the crowd and zombie materialisers will implement later, so the data layer already
    ///     produces exactly the requests those systems will consume.
    /// </summary>
    public sealed class LoggingPopulationMaterializer : IPopulationMaterializer
    {
        public float LogIntervalSeconds = 30f;

        private int[] _t0 = Array.Empty<int>();
        private int[] _t1 = Array.Empty<int>();
        private int[] _t2Civilians = Array.Empty<int>();
        private int[] _t2Zombies = Array.Empty<int>();
        private int _cityCount;
        private float _nextLogAt;

        public PopulationTierCounts TierCounts { get; private set; }
        public long RequestedSpawns { get; private set; }
        public long RequestedDespawns { get; private set; }
        public int LastRequestedSpawns { get; private set; }
        public int LastRequestedDespawns { get; private set; }

        public void BeginUpdate(int cityCount)
        {
            _cityCount = Math.Max(0, cityCount);
            EnsureCapacity(_cityCount);
            for (var i = 0; i < _cityCount; i++)
            {
                _t0[i] = 0;
                _t1[i] = 0;
                _t2Civilians[i] = 0;
                _t2Zombies[i] = 0;
            }

            LastRequestedSpawns = 0;
            LastRequestedDespawns = 0;
        }

        public void BeginUpdate(in PopulationUpdateContext context)
        {
            BeginUpdate(context.CityCount);
        }

        public void Dispose()
        {
        }

        public void Apply(in PopulationZoneReport report)
        {
            if (report.CityIndex < 0 || report.CityIndex >= _cityCount) return;
            _t0[report.CityIndex] = report.T0Civilians;
            _t1[report.CityIndex] = report.T1Proxies;
            _t2Civilians[report.CityIndex] = report.T2Civilians;
            _t2Zombies[report.CityIndex] = report.T2Zombies;
            LastRequestedSpawns += report.RequestedSpawns;
            LastRequestedDespawns += report.RequestedDespawns;
        }

        public void EndUpdate()
        {
            var t0 = 0;
            var t1 = 0;
            var t2Civilians = 0;
            var t2Zombies = 0;
            for (var i = 0; i < _cityCount; i++)
            {
                t0 += _t0[i];
                t1 += _t1[i];
                t2Civilians += _t2Civilians[i];
                t2Zombies += _t2Zombies[i];
            }

            TierCounts = new PopulationTierCounts(t0, t1, t2Civilians, t2Zombies);
            RequestedSpawns += LastRequestedSpawns;
            RequestedDespawns += LastRequestedDespawns;
            LogIfDue();
        }

        private void LogIfDue()
        {
            if (Time.unscaledTime < _nextLogAt) return;
            _nextLogAt = Time.unscaledTime + Mathf.Max(1f, LogIntervalSeconds);
            Debug.Log("[Population] materializer (no spawning): T0=" + TierCounts.T0 +
                      " T1=" + TierCounts.T1 + " T2civ=" + TierCounts.T2Civilians +
                      " T2zomb=" + TierCounts.T2Zombies + " spawnsRequested=" + LastRequestedSpawns +
                      " despawnsRequested=" + LastRequestedDespawns +
                      " lifetimeSpawns=" + RequestedSpawns + " lifetimeDespawns=" + RequestedDespawns + ".");
        }

        private void EnsureCapacity(int cityCount)
        {
            if (_t0.Length >= cityCount) return;
            var capacity = Math.Max(4, cityCount);
            _t0 = new int[capacity];
            _t1 = new int[capacity];
            _t2Civilians = new int[capacity];
            _t2Zombies = new int[capacity];
        }
    }
}
