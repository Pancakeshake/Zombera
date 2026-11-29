// SummaryModels.cs — the deterministic output shapes: summary.json, golden/seed-1.json and the invariant
// list. No timestamps and no wall-clock values live here, so the files hash identically on every run.

using System.Collections.Generic;

namespace Zombera.Sandbox.Metrics
{
    internal sealed class InvariantResult
    {
        public string Id { get; set; }
        public bool Passed { get; set; }
        public string Detail { get; set; }
    }

    internal sealed class CountBlock
    {
        public int Alive { get; set; }
        public int Sheltering { get; set; }
        public int Infected { get; set; }
        public int Collapsed { get; set; }
        public int Turned { get; set; }
        public int Dead { get; set; }
        public int Fled { get; set; }
        public int FrontCells { get; set; }
        public float FrontRadiusM { get; set; }
    }

    internal sealed class CitySummary
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public int Houses { get; set; }
        public int ResidentialHouses { get; set; }
        public int Households { get; set; }
        public int Persons { get; set; }
        public int CitySeed { get; set; }
        public CountBlock Day3 { get; set; }
        public CountBlock Day7 { get; set; }
    }

    internal sealed class TotalsSummary
    {
        public int Cities { get; set; }
        public int Records { get; set; }
        public int Buildings { get; set; }
        public int Lots { get; set; }
        public int Streets { get; set; }
        public int RoadPolylines { get; set; }
        public int CitySites { get; set; }
        public int LandmarkSites { get; set; }
        public int ResidentialBuildings { get; set; }
    }

    internal sealed class LiveReference
    {
        public string Log { get; set; } = "[Population] bootstrapped 17 cities, 5695 records, seed 1.";
        public int Cities { get; set; } = 17;
        public int Records { get; set; } = 5695;
    }

    internal sealed class SummaryRoot
    {
        public int Seed { get; set; }
        public int Days { get; set; }
        public float TickSeconds { get; set; }
        public int WorldTickEvery { get; set; }
        public string RenderCity { get; set; }
        public TotalsSummary Totals { get; set; }
        public List<CitySummary> Cities { get; set; }
        public LiveReference Live { get; set; }
        public List<InvariantResult> Invariants { get; set; }
    }

    internal sealed class GoldenCity
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int Houses { get; set; }
        public int Persons { get; set; }
        public int CitySeed { get; set; }
        public CountBlock Day3 { get; set; }
        public CountBlock Day7 { get; set; }
    }

    internal sealed class GoldenRoot
    {
        public int Seed { get; set; }
        public int Days { get; set; }
        public int Cities { get; set; }
        public int Records { get; set; }
        public int FrameCount { get; set; }
        public string MetricsSha256 { get; set; }
        public string SummarySha256 { get; set; }
        public List<GoldenCity> PerCity { get; set; }
        public List<KeyValuePair<string, int>> CitySeeds { get; set; }
    }
}
