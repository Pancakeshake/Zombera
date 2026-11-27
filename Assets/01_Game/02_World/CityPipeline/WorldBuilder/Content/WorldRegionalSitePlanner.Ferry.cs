using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Schedules a local ferry only once two accessible banks and a water corridor have been verified.
    public static partial class WorldRegionalSitePlanner
    {
        private const float MaximumFerryDistance = 1800f;
        private const int MaximumFerrySearches = 24;

        private static void TryAddFerryLandings(in RegionalSiteContext context, List<RegionalSite> result,
            List<WaterfrontCandidate> coast)
        {
            var candidates = new List<WaterfrontCandidate>();
            foreach (var shore in coast)
                AddFerryCandidate(in context, result, shore, candidates);
            FindExtraFerryLandings(in context, result, candidates);
            candidates.Sort(CompareWaterfronts);
            var pairs = BuildFerryPairs(candidates);
            for (var i = 0; i < Mathf.Min(pairs.Count, MaximumFerrySearches); i++)
            {
                var a = pairs[i].First;
                var b = pairs[i].Second;
                var path = FindFerryWater(in context, a.WetEnd, b.WetEnd);
                if (path == null)
                    continue;
                result.Add(BuildFerryLanding(in context, a, path));
                path = new List<Vector2>(path);
                path.Reverse();
                result.Add(BuildFerryLanding(in context, b, path));
                return;
            }
        }

        private static void FindExtraFerryLandings(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            List<WaterfrontCandidate> into)
        {
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    SurveyFerryRoad(in context, sites, road, road.pointsXZ[i - 1], road.pointsXZ[i], into);
            }
        }

        private static void SurveyFerryRoad(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, Vector2 start, Vector2 end, List<WaterfrontCandidate> into)
        {
            var length = Vector2.Distance(start, end);
            if (length < 12f)
                return;
            var side = SideOf((end - start) / length);
            var count = Mathf.Clamp(Mathf.CeilToInt(length / 18f), 1, 100);
            for (var i = 0; i < count; i++)
            {
                var point = Vector2.Lerp(start, end, (i + 0.5f) / count);
                if (!HasFerryShoreNear(in context, point) || !IsDry(in context, point, road.widthMeters * 0.5f))
                    continue;
                SurveyFerryBearings(in context, sites, road, point, side, into);
            }
        }

        private static bool HasFerryShoreNear(in RegionalSiteContext context, Vector2 point) =>
            TryWaterAt(in context, point, out var water) && water.DistanceMeters <= 220f;

        private static void SurveyFerryBearings(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, Vector2 point, Vector2 side, List<WaterfrontCandidate> into)
        {
            for (var bearing = -2; bearing <= 2; bearing++)
            {
                var direction = RotateCampAxis(side, bearing, 7);
                SurveyFerryShore(in context, sites, road, point, direction, into);
                SurveyFerryShore(in context, sites, road, point, -direction, into);
            }
        }

        private static void SurveyFerryShore(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, Vector2 point, Vector2 outward, List<WaterfrontCandidate> into)
        {
            var candidate = new WaterfrontCandidate { Road = road, Frontage = point, Waterward = outward };
            if (!TraceShore(in context, candidate, WorldWaterClass.Ocean, 220))
                return;
            var bank = candidate.Bank;
            for (var inset = 6; inset <= 21; inset += 3)
            {
                var shoreward = bank - outward * inset;
                if (Vector2.Distance(point, shoreward) < road.widthMeters * 0.5f + 5f)
                    break;
                candidate.Bank = shoreward;
                // Landings accept a pile-supported deck over a small dry boarding area.
                if (!TryFitCampPad(in context, shoreward, outward, 4f, 4f, 3.25f, out var pad))
                    continue;
                candidate.Score = Vector2.Distance(point, shoreward) + pad.Rise * 10f;
                AddFerryCandidate(in context, sites, candidate, into);
            }
        }

        private static void AddFerryCandidate(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            WaterfrontCandidate source, List<WaterfrontCandidate> into)
        {
            if (!IsCampGround(in context, source.Bank) || !ClearsRegionalSites(source.Bank, sites, 4f) ||
                !CampSegmentIsWalkable(in context, source.Frontage, source.Bank, 0.36f, 2f) ||
                !ShoreApproachClearsOthers(in context, source.Road, source.Frontage, source.Bank))
                return;
            var berth = FindFerryBerth(in context, source);
            if (!berth.HasValue || !FerryDeckFits(in context, sites, source, berth.Value))
                return;
            AppendDistinctFerryLanding(source, berth.Value, into);
        }

        private static Vector2? FindFerryBerth(in RegionalSiteContext context, WaterfrontCandidate shore)
        {
            for (var extra = 0; extra <= 33; extra += 3)
            {
                var point = shore.WetEnd + shore.Waterward * extra;
                if (Vector2.Distance(shore.Bank, point) > 75f)
                    break;
                if (FerryHasNavigableFootprint(in context, point))
                    return point;
            }

            return null;
        }

        private static bool FerryDeckFits(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            WaterfrontCandidate shore, Vector2 end)
        {
            if (!WaterfrontSupports(in context, shore, shore.Bank, end, 3f))
                return false;
            var count = Mathf.CeilToInt(Vector2.Distance(shore.Bank, end) / 4f);
            for (var i = 0; i <= count; i++)
            {
                var point = Vector2.Lerp(shore.Bank, end, (float)i / count);
                if (!ClearsRegionalSites(point, sites, 3f))
                    return false;
            }
            return true;
        }

        private static void AppendDistinctFerryLanding(WaterfrontCandidate source, Vector2 berth,
            List<WaterfrontCandidate> into)
        {
            var candidate = new WaterfrontCandidate
            {
                Road = source.Road, Frontage = source.Frontage, Bank = source.Bank,
                Waterward = source.Waterward, WetEnd = berth, Score = source.Score
            };
            for (var i = 0; i < into.Count; i++)
            {
                if (into[i].Road.id != candidate.Road.id ||
                    (into[i].WetEnd - berth).sqrMagnitude > 36f * 36f)
                    continue;
                if (candidate.Score < into[i].Score)
                    into[i] = candidate;
                return;
            }
            into.Add(candidate);
        }

        private static List<(WaterfrontCandidate First, WaterfrontCandidate Second, float Score)> BuildFerryPairs(
            List<WaterfrontCandidate> candidates)
        {
            var result = new List<(WaterfrontCandidate First, WaterfrontCandidate Second, float Score)>();
            var count = Mathf.Min(candidates.Count, 128);
            for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++)
            {
                var first = candidates[i];
                var second = candidates[j];
                var distance = Vector2.Distance(first.WetEnd, second.WetEnd);
                if (first.Road.id != second.Road.id && distance >= 160f && distance <= MaximumFerryDistance)
                    result.Add((first, second, distance + first.Score + second.Score));
            }
            result.Sort((a, b) =>
            {
                var score = a.Score.CompareTo(b.Score);
                if (score != 0) return score;
                score = CompareWaterfronts(a.First, b.First);
                return score != 0 ? score : CompareWaterfronts(a.Second, b.Second);
            });
            return result;
        }

        private static RegionalSite BuildFerryLanding(in RegionalSiteContext context, WaterfrontCandidate coast,
            List<Vector2> path)
        {
            var deck = GroundOutline((coast.Bank + coast.WetEnd) * 0.5f,
                coast.Waterward, 6f, Vector2.Distance(coast.Bank, coast.WetEnd));
            return new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.FerryLanding, coast.Road.id),
                RegionalSiteKind.FerryLanding, coast.Bank, deck,
                new[] { new RegionalSitePart("FerryLanding", "Ferry landing", deck) },
                new[]
                {
                    new RegionalAccess("FootPath", coast.Road.id, new[] { coast.Frontage, coast.Bank }),
                    new RegionalAccess("FerryBoardwalk", coast.Road.id, new[] { coast.Bank, coast.WetEnd }),
                    new RegionalAccess("FerryRoute", coast.Road.id, path.AsReadOnly())
                });
        }

        private sealed class FerryWaterSearch
        {
            public readonly Dictionary<int, float> Distance = new();
            public readonly Dictionary<int, int> Parent = new();
            public readonly HashSet<int> Expanded = new();
            public readonly BiomeFrontierHeap Frontier = new(64);
            public readonly int Origin, Destination;
            public readonly Vector2 DestinationPoint;
            public readonly float MaximumLength;
            public FerryWaterSearch(int origin, int destination, Vector2 destinationPoint, float maximumLength)
            {
                Origin = origin;
                Destination = destination;
                DestinationPoint = destinationPoint;
                MaximumLength = maximumLength;
                Distance[origin] = 0f;
                Frontier.Push(origin, 0f, (uint)origin);
            }
        }

        private static List<Vector2> FindFerryWater(in RegionalSiteContext context, Vector2 start, Vector2 end)
        {
            if (ClearFerryWater(in context, start, end))
                return new List<Vector2> { start, end };
            if (!FindFerryGridEndpoint(in context, start, out var first) ||
                !FindFerryGridEndpoint(in context, end, out var last))
                return null;
            var maxLength = Mathf.Min(2300f, Vector2.Distance(start, end) * 2.6f);
            var search = new FerryWaterSearch(first, last, end, maxLength);
            while (search.Expanded.Count < 12000 && search.Frontier.TryPop(out var current))
            {
                if (!search.Expanded.Add(current))
                    continue;
                if (current == search.Destination)
                    return FinishFerryWater(in context, search, start, end);
                ExpandFerryWater(in context, search, current);
            }
            return null;
        }

        private static bool FindFerryGridEndpoint(in RegionalSiteContext context, Vector2 endpoint, out int best)
        {
            best = -1;
            var bestDistance = float.PositiveInfinity;
            var water = context.Hydrology;
            var relative = (endpoint - water.OriginXZ) / water.CellSizeMeters;
            var x0 = Mathf.FloorToInt(relative.x);
            var z0 = Mathf.FloorToInt(relative.y);
            for (var z = z0 - 2; z <= z0 + 2; z++)
            for (var x = x0 - 2; x <= x0 + 2; x++)
            {
                if (!FerryGridContains(water, x, z))
                    continue;
                var index = water.Index(x, z);
                var point = FerryCellCenter(water, index);
                var distance = (point - endpoint).sqrMagnitude;
                if (distance >= bestDistance || !ClearFerryWater(in context, endpoint, point))
                    continue;
                bestDistance = distance;
                best = index;
            }
            return best >= 0;
        }

        private static void ExpandFerryWater(in RegionalSiteContext context, FerryWaterSearch search, int current)
        {
            var water = context.Hydrology;
            var from = FerryCellCenter(water, current);
            foreach (var delta in TrailNeighbors)
            {
                var x = current % water.Width + delta.x;
                var z = current / water.Width + delta.y;
                if (!FerryGridContains(water, x, z))
                    continue;
                var next = water.Index(x, z);
                var to = FerryCellCenter(water, next);
                var length = search.Distance[current] + Vector2.Distance(from, to);
                var estimate = length + Vector2.Distance(to, search.DestinationPoint);
                if (search.Expanded.Contains(next) || estimate > search.MaximumLength ||
                    (search.Distance.TryGetValue(next, out var existing) && existing <= length) ||
                    !ClearFerryWater(in context, from, to))
                    continue;
                search.Distance[next] = length;
                search.Parent[next] = current;
                search.Frontier.Push(next, -estimate, (uint)next);
            }
        }

        private static List<Vector2> FinishFerryWater(in RegionalSiteContext context, FerryWaterSearch search,
            Vector2 start, Vector2 end)
        {
            var path = new List<Vector2> { end };
            for (var cell = search.Destination;; cell = search.Parent[cell])
            {
                var point = FerryCellCenter(context.Hydrology, cell);
                if ((path[^1] - point).sqrMagnitude > 0.01f)
                    path.Add(point);
                if (cell == search.Origin)
                    break;
            }
            if ((path[^1] - start).sqrMagnitude > 0.01f)
                path.Add(start);
            path.Reverse();
            return SimplifyFerryWater(in context, path);
        }

        private static List<Vector2> SimplifyFerryWater(in RegionalSiteContext context, List<Vector2> path)
        {
            var line = new List<Vector2> { path[0] };
            for (var i = 1; i < path.Count - 1; i++)
            {
                if (!ClearFerryWater(in context, line[^1], path[i + 1]))
                    line.Add(path[i]);
            }
            line.Add(path[^1]);
            return line;
        }

        private static bool FerryGridContains(HydrologyPlan water, int x, int z) =>
            x >= 0 && x < water.Width && z >= 0 && z < water.Height;

        private static Vector2 FerryCellCenter(HydrologyPlan water, int cell) =>
            water.OriginXZ + new Vector2(cell % water.Width + 0.5f, cell / water.Width + 0.5f) * water.CellSizeMeters;

        private static bool ClearFerryWater(in RegionalSiteContext context, Vector2 start, Vector2 end)
        {
            var count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 4f));
            for (var i = 0; i <= count; i++)
                if (!FerryHasNavigableFootprint(in context, Vector2.Lerp(start, end, (float)i / count)))
                    return false;
            return true;
        }

        private static bool FerryHasNavigableFootprint(in RegionalSiteContext context, Vector2 point)
        {
            for (var x = -1; x <= 1; x++)
            for (var z = -1; z <= 1; z++)
                if (!SuitableFerryWater(in context, point + new Vector2(x * 4f, z * 4f)))
                    return false;
            return true;
        }
    }
}
