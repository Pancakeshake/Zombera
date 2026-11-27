using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Plans one connected sea-lane tree through the main >= 4 m water body: harbour jetties are the
    ///     major ports, ferry landings are the secondary docks. A deterministic minimum spanning tree of
    ///     depth-weighted A* paths carries the ferry/cargo timetables.
    /// </summary>
    public static partial class SeaLanePlanner
    {
        public const float MinimumDepthMeters = 4f;
        public const float MaximumAnchorMeters = 400f;
        private const float DiagonalStep = 1.41421356f;
        private const float FerrySpeedMetersPerSecond = 9f;
        private const float CargoSpeedMetersPerSecond = 6f;
        private const int FerryIntervalMinutes = 45;
        private const int CargoIntervalMinutes = 120;
        private const int FirstDepartureMinute = 360;
        private const int LastDepartureMinute = 1320;
        private const float SampleStepMeters = 15f;

        private struct Candidate
        {
            public ulong Id;
            public string Name;
            public bool Major;
            public Vector2 Center;
            public Vector2 Berth;
            public Vector2 Anchor;
            public float OffsetMeters;
            public bool HasApproach;
        }

        public static SeaLanePlan Plan(int seed, HydrologyPlan hydrology, IReadOnlyList<RegionalSite> sites)
        {
            if (hydrology == null || hydrology.Width <= 0 || hydrology.Height <= 0 || sites == null || sites.Count == 0)
                return new SeaLanePlan(seed);

            var width = hydrology.Width;
            var height = hydrology.Height;
            var count = width * height;
            var deep = new bool[count];
            for (var index = 0; index < count; index++)
                deep[index] = hydrology.WaterClass[index] == WorldWaterClass.Ocean &&
                              hydrology.DepthMeters[index] >= MinimumDepthMeters;

            var main = new bool[count];
            var labels = new int[count];
            var queue = new int[count];
            var sizes = new List<int>(8);
            BuildMainBody(deep, width, height, main, labels, queue, sizes);

            var candidates = new List<Candidate>(sites.Count);
            var excluded = new List<string>(2);
            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;
                var major = site.Kind == RegionalSiteKind.HarborJetty;
                if (!major && site.Kind != RegionalSiteKind.FerryLanding)
                    continue;
                var berth = BerthXZ(site);
                if (!TryFindAnchor(hydrology, main, berth, out var anchor, out var offset, out var hasApproach))
                {
                    if (major)
                        excluded.Add(DisplayName(site));
                    continue;
                }

                candidates.Add(new Candidate
                {
                    Id = site.Id,
                    Name = DisplayName(site),
                    Major = major,
                    Center = site.CenterXZ,
                    Berth = berth,
                    Anchor = anchor,
                    OffsetMeters = offset,
                    HasApproach = hasApproach
                });
            }

            candidates.Sort(CompareCandidates);
            var tree = BuildTree(candidates);
            var routes = new List<RegionalBoatRoute>(tree.Count / 2);
            for (var i = 0; i < tree.Count; i += 2)
            {
                var route = BuildRoute(seed, hydrology, main, candidates, tree[i], tree[i + 1]);
                if (route != null)
                    routes.Add(route);
            }

            var ports = new List<SeaLanePort>(candidates.Count);
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                ports.Add(new SeaLanePort
                {
                    Id = candidate.Id,
                    Name = candidate.Name,
                    Major = candidate.Major,
                    CenterXZ = candidate.Center,
                    BerthXZ = candidate.Berth,
                    AnchorXZ = candidate.Anchor,
                    AnchorOffsetMeters = candidate.OffsetMeters,
                    HasApproach = candidate.HasApproach
                });
            }

            return new SeaLanePlan(seed, ports.AsReadOnly(), routes.AsReadOnly(), excluded.AsReadOnly());
        }

        private static RegionalBoatRoute BuildRoute(int seed, HydrologyPlan water, bool[] navigable,
            List<Candidate> nodes, int fromIndex, int toIndex)
        {
            var from = nodes[fromIndex];
            var to = nodes[toIndex];
            var start = CellIndex(water, from.Anchor);
            var goal = CellIndex(water, to.Anchor);
            var cells = FindWaterPath(navigable, water.DepthMeters, water.Width, water.Height, start, goal);
            if (cells == null)
                return null;
            var path = new Vector2[cells.Length];
            var length = 0f;
            for (var i = 0; i < cells.Length; i++)
            {
                var x = cells[i] % water.Width;
                var z = cells[i] / water.Width;
                path[i] = new Vector2(water.OriginXZ.x + (x + 0.5f) * water.CellSizeMeters,
                    water.OriginXZ.y + (z + 0.5f) * water.CellSizeMeters);
                if (i > 0)
                    length += Vector2.Distance(path[i - 1], path[i]);
            }

            var kind = from.Major && to.Major ? "cargo" : "ferry";
            Timetable(length, kind, out var duration, out var interval, out var first, out var departures);
            var hash = new StableHash64(unchecked((ulong)(uint)seed));
            hash.Append("w13-sea-lane");
            hash.Append(from.Id);
            hash.Append(to.Id);
            var route = new RegionalBoatRoute
            {
                Id = hash.Finalize(),
                FromPortId = from.Id,
                ToPortId = to.Id,
                FromName = from.Name,
                ToName = to.Name,
                Kind = kind,
                WaterPath = path,
                LengthMeters = length,
                DurationMinutes = duration,
                IntervalMinutes = interval,
                FirstDepartureMinute = first,
                DepartureCount = departures
            };
            SampleRoute(water, path, out route.LaneSamples, out route.LandSamples, out route.ShallowSamples);
            return route;
        }

        private static int CompareCandidates(Candidate a, Candidate b)
        {
            var compare = a.Id.CompareTo(b.Id);
            return compare != 0 ? compare : string.CompareOrdinal(a.Name, b.Name);
        }

        private static List<int> BuildTree(List<Candidate> nodes)
        {
            var count = nodes.Count;
            var edges = new List<int>(Mathf.Max(0, (count - 1) * 2));
            if (count < 2)
                return edges;
            var inside = new bool[count];
            var bestDistance = new float[count];
            var bestFrom = new int[count];
            for (var i = 0; i < count; i++)
            {
                bestDistance[i] = float.MaxValue;
                bestFrom[i] = -1;
            }

            var start = 0;
            for (var i = 0; i < count; i++)
                if (nodes[i].Major)
                {
                    start = i;
                    break;
                }

            inside[start] = true;
            UpdateNearest(nodes, inside, bestDistance, bestFrom, start);
            for (var added = 0; added < count - 1; added++)
            {
                var next = -1;
                var nearest = float.MaxValue;
                for (var i = 0; i < count; i++)
                {
                    if (inside[i] || bestDistance[i] >= nearest)
                        continue;
                    nearest = bestDistance[i];
                    next = i;
                }

                if (next < 0)
                    break;
                edges.Add(bestFrom[next]);
                edges.Add(next);
                inside[next] = true;
                UpdateNearest(nodes, inside, bestDistance, bestFrom, next);
            }

            return edges;
        }

        private static void UpdateNearest(List<Candidate> nodes, bool[] inside, float[] bestDistance, int[] bestFrom,
            int from)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                if (inside[i])
                    continue;
                var distance = (nodes[from].Anchor - nodes[i].Anchor).sqrMagnitude;
                if (distance >= bestDistance[i])
                    continue;
                bestDistance[i] = distance;
                bestFrom[i] = from;
            }
        }
    }
}
