// Scope: PlaceFactionSites (stage 58) placement planner, docs/faction-presence-design.md §3-§4. Pure and deterministic per seed.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static class FactionSitePlanner
    {
        public const float CandidateStepMeters = 100f;
        public const int CandidatesPerSite = 64;
        public const float PoiMarginMeters = 30f;

        sealed class Candidate
        {
            public float X, Z, Distance, Percentile;
            public FactionSiteGround Ground;
        }

        /// <param name="seed">The derived "faction-sites" subsystem seed.</param>
        public static FactionSitePlan Plan(int seed, FactionSiteMapSize size, IFactionSiteTerrain terrain)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            List<Candidate> candidates = BuildCandidates(terrain);
            var plan = new FactionSitePlan { CandidateCount = candidates.Count };
            foreach (FactionSiteKind kind in FactionSiteRules.PlacementOrder)
                for (int ordinal = 0; ordinal < FactionSiteRules.CountOf(size, kind); ordinal++)
                    PlaceOne(seed, size, terrain, candidates, plan, kind, ordinal);
            return plan;
        }

        /// <summary>Percentile of a distance among candidate distances sorted ascending: share strictly closer, 0-100.</summary>
        public static float PercentileOf(float distance, IReadOnlyList<float> sortedDistances)
        {
            int lo = 0, hi = sortedDistances.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sortedDistances[mid] < distance) lo = mid + 1; else hi = mid;
            }
            return sortedDistances.Count < 2 ? 0f : 100f * lo / (sortedDistances.Count - 1);
        }

        /// <summary>Land candidates outside cities on a fixed 100 m lattice (cell centres), sorted by distance from the anchor.</summary>
        static List<Candidate> BuildCandidates(IFactionSiteTerrain terrain)
        {
            int cells = (int)(terrain.SizeMeters / CandidateStepMeters);
            var list = new List<Candidate>(cells * cells);
            for (int i = 0; i < cells; i++)
                for (int j = 0; j < cells; j++)
                    AddCandidate(terrain, list, terrain.MinX + (i + 0.5f) * CandidateStepMeters, terrain.MinZ + (j + 0.5f) * CandidateStepMeters);
            list.Sort(CompareByDistance);
            var distances = new float[list.Count];
            for (int i = 0; i < list.Count; i++) distances[i] = list[i].Distance;
            foreach (Candidate c in list) c.Percentile = PercentileOf(c.Distance, distances);
            return list;
        }

        static void AddCandidate(IFactionSiteTerrain terrain, List<Candidate> list, float x, float z)
        {
            FactionSiteGround g = terrain.Sample(x, z);
            if (!g.IsLand || g.InsideCity) return;
            float dx = x - terrain.AnchorX, dz = z - terrain.AnchorZ;
            list.Add(new Candidate { X = x, Z = z, Ground = g, Distance = MathF.Sqrt(dx * dx + dz * dz) });
        }

        static int CompareByDistance(Candidate a, Candidate b)
        {
            int c = a.Distance.CompareTo(b.Distance);
            if (c != 0) return c;
            c = a.X.CompareTo(b.X);
            return c != 0 ? c : a.Z.CompareTo(b.Z);
        }

        static void PlaceOne(int seed, FactionSiteMapSize size, IFactionSiteTerrain terrain, List<Candidate> candidates,
            FactionSitePlan plan, FactionSiteKind kind, int ordinal)
        {
            FactionSiteRule rule = FactionSiteRules.Get(kind);
            Candidate best = Pick(seed, size, terrain, candidates, plan, rule, ordinal);
            bool relaxed = best == null;
            if (relaxed) best = Pick(seed, size, terrain, candidates, plan, rule.Relaxed(), ordinal);
            // Last resort for a ranked headquarters, as on Small: the farthest valid spot, window and start minimum dropped.
            bool farthest = best == null && rule.IsHeadquarters && rule.Ranked;
            if (farthest)
            {
                FactionSiteRule open = rule.Relaxed();
                open.Ranked = false;
                best = Pick(seed, size, terrain, candidates, plan, open, ordinal, true);
            }
            if (best != null)
            {
                plan.Sites.Add(MakeRecord(seed, kind, ordinal, plan.Sites.Count, rule, best, relaxed, farthest));
                return;
            }
            string where = $"seed {seed}, {size}";
            if (rule.IsHeadquarters)
                throw new FactionSitePlacementException($"PlaceFactionSites: no valid spot for headquarters {kind} even with the relaxed rule ({where}).", kind, plan);
            plan.Dropped.Add($"PlaceFactionSites: dropped {kind} #{ordinal}, no valid spot ({where}).");
        }

        static Candidate Pick(int seed, FactionSiteMapSize size, IFactionSiteTerrain terrain, List<Candidate> candidates,
            FactionSitePlan plan, FactionSiteRule rule, int ordinal, bool lastResort = false)
        {
            bool farthest = lastResort || FarthestValidSpot(size, rule.Kind);
            float minStart = farthest ? 0f : rule.MinStartDistance;
            var pool = new List<Candidate>();
            foreach (Candidate c in candidates)
                if (Fits(c, rule, minStart) && Clear(terrain, c, rule) && Spaced(plan, c, rule)) pool.Add(c);
            if (pool.Count == 0) return null;
            return farthest ? pool[pool.Count - 1] : BestOfSample(seed, rule, ordinal, pool, plan);
        }

        /// <summary>§3: on Small the stronghold's 3,500 m minimum cannot fit, so it takes the farthest valid spot.</summary>
        static bool FarthestValidSpot(FactionSiteMapSize size, FactionSiteKind kind) =>
            size == FactionSiteMapSize.Small && kind == FactionSiteKind.Stronghold;

        static bool Fits(Candidate c, FactionSiteRule r, float minStart)
        {
            FactionSiteGround g = c.Ground;
            return (g.Biome & r.Biomes) != 0
                && g.SlopeDegrees <= r.MaxSlope
                && In(g.RoadDistance, r.RoadMin, r.RoadMax)
                && In(r.CityDistance(g), r.CityEdgeMin, r.CityEdgeMax)
                && In(g.MetropolisEdgeDistance, r.MetroEdgeMin, r.MetroEdgeMax)
                && In(g.OtherCityEdgeDistance, r.OtherCityEdgeMin, r.OtherCityEdgeMax)
                && g.WaterDistance >= r.WaterMin
                && In(g.FreshWaterDistance, r.FreshWaterMin, r.FreshWaterMax)
                && g.PoiClearance >= PoiMarginMeters
                && c.Distance >= minStart
                && (!r.Ranked || In(c.Percentile, r.PercentileMin, r.PercentileMax));
        }

        static bool In(float v, float min, float max) => v >= min && v <= max;

        static bool Spaced(FactionSitePlan plan, Candidate c, FactionSiteRule rule)
        {
            foreach (FactionSiteRecord site in plan.Sites)
            {
                float dx = site.X - c.X, dz = site.Z - c.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) < FactionSiteRules.RequiredSpacing(rule.Kind, site.Kind, rule.SpacingScale)) return false;
            }
            return true;
        }

        /// <summary>The footprint at any yaw (its half-diagonal circle) stays on the map and clear of water, cities and POI exclusion.</summary>
        static bool Clear(IFactionSiteTerrain t, Candidate c, FactionSiteRule rule)
        {
            float r = rule.HalfDiagonal;
            FactionSiteGround g = c.Ground;
            return g.WaterDistance >= r && g.SettlementEdgeDistance >= r && g.PoiClearance >= r
                && c.X - r >= t.MinX && c.Z - r >= t.MinZ
                && c.X + r <= t.MinX + t.SizeMeters && c.Z + r <= t.MinZ + t.SizeMeters;
        }

        /// <summary>§3 search: up to 64 seeded candidates from the valid pool, best fit inside the ranges wins.</summary>
        static Candidate BestOfSample(int seed, FactionSiteRule rule, int ordinal, List<Candidate> pool, FactionSitePlan plan)
        {
            int n = pool.Count, draws = Math.Min(CandidatesPerSite, n);
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Candidate best = null;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < draws; i++)
            {
                int j = i + (int)(Draw(seed, rule.Kind, ordinal, i) % (ulong)(n - i));
                (order[i], order[j]) = (order[j], order[i]);
                Candidate c = pool[order[i]];
                float score = Score(c, rule, plan);
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        static ulong Draw(int seed, FactionSiteKind kind, int ordinal, int draw)
        {
            var h = new StableHash64();
            h.Append(seed);
            h.Append("faction-sites.draw");
            h.Append((int)kind);
            h.Append(ordinal);
            h.Append(draw);
            return h.Finalize();
        }

        static float Score(Candidate c, FactionSiteRule r, FactionSitePlan plan)
        {
            FactionSiteGround g = c.Ground;
            float s = Band(g.RoadDistance, r.RoadMin, r.RoadMax) + Band(r.CityDistance(g), r.CityEdgeMin, r.CityEdgeMax)
                + Band(g.MetropolisEdgeDistance, r.MetroEdgeMin, r.MetroEdgeMax)
                + Band(g.OtherCityEdgeDistance, r.OtherCityEdgeMin, r.OtherCityEdgeMax)
                + Band(g.FreshWaterDistance, r.FreshWaterMin, r.FreshWaterMax);
            if (g.HighwayId >= 0 && HighwayTaken(plan, r.Kind, g.HighwayId)) s -= 1f; // prefer a different highway per variant
            if (r.Kind == FactionSiteKind.TradingPost) s += 2f * (1f - MathF.Min(1f, g.HighwayMidpointDistance / 1500f));
            return s;
        }

        /// <summary>1 at the middle of a closed range, 0 at its ends; a minimum-only range saturates 500 m past the minimum.</summary>
        static float Band(float v, float min, float max)
        {
            if (float.IsPositiveInfinity(max)) return min <= 0f ? 0f : MathF.Min(1f, (v - min) / 500f);
            float half = 0.5f * (max - min);
            return half <= 0f ? 0f : 1f - MathF.Abs(v - (min + half)) / half;
        }

        static bool HighwayTaken(FactionSitePlan plan, FactionSiteKind kind, int highwayId)
        {
            foreach (FactionSiteRecord site in plan.Sites)
                if (site.Kind == kind && site.HighwayId == highwayId) return true;
            return false;
        }

        static FactionSiteRecord MakeRecord(int seed, FactionSiteKind kind, int ordinal, int siteIndex, FactionSiteRule rule,
            Candidate c, bool relaxed, bool farthest)
        {
            var h = new StableHash64();
            h.Append(seed);
            h.Append("faction-sites");
            h.Append((int)kind);
            h.Append(ordinal);
            ulong stableId = h.Finalize();
            FactionSlot[] slots = FactionSiteRosters.Build(kind);
            return new FactionSiteRecord
            {
                StableId = stableId, FactionId = rule.FactionId, Kind = kind, SiteIndex = siteIndex,
                X = c.X, Z = c.Z, YawDegrees = c.Ground.RoadBearingDegrees, FootprintX = rule.FootprintX, FootprintZ = rule.FootprintZ,
                Slots = slots, ReserveCount = FactionSiteRosters.ReserveOf(slots),
                MapMarkerId = "faction-site:" + stableId.ToString(CultureInfo.InvariantCulture),
                Relaxed = relaxed, Farthest = farthest, Percentile = c.Percentile, HighwayId = c.Ground.HighwayId,
            };
        }
    }
}
