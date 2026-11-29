// Scope: F5 roaming harness setup: groups per faction site (roaming groups design §3) and stand-in hordes (§3e) for one seed.
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Factions;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static class RoamingSetup
    {
        const float Walk = 1.4f;
        const float HordeSpeed = 0.6f;
        const float HordeRadius = 800f;
        const float HordeSiteClearance = 300f;

        public static List<RoamingGroup> Build(IFactionSiteTerrain t, FactionSitePlan plan, FactionSiteMapSize size, int seed,
            RoamingRoutes routes, Dictionary<int, float> strength)
        {
            var groups = new List<RoamingGroup>();
            var b = new Builder { Seed = seed, Groups = groups, Strength = strength };
            foreach (var site in plan.Sites) b.AddSite(site, plan, size);
            AddHordes(b, t, plan, size, routes);
            return groups;
        }

        sealed class Builder
        {
            public int Seed;
            public List<RoamingGroup> Groups;
            public Dictionary<int, float> Strength;

            public void AddSite(FactionSiteRecord site, FactionSitePlan plan, FactionSiteMapSize size)
            {
                switch (site.Kind)
                {
                    case FactionSiteKind.AmateurGang: Camp(site, "AmateurRoamers", RouteShape.Wander, 600f, 2); break;
                    case FactionSiteKind.ThugGang: Camp(site, "ThugRoamers", RouteShape.Wander, 900f, 3); break;
                    case FactionSiteKind.RaiderCrew: Camp(site, "RaiderRun", RouteShape.Loop, 1500f, 4); break;
                    case FactionSiteKind.Stronghold: Ranked(site, "WarbandRanging", 4000f, "member", 5, 4f, 8f); break;
                    case FactionSiteKind.ArmyHq:
                    case FactionSiteKind.ArmyBase: Ranked(site, "ArmyPatrol", 3000f, "soldier", 3, 2f, 4f); break;
                    case FactionSiteKind.Town: Caravans(site, plan, size); break;
                }
            }

            // Rank-and-file roamers: base..base+1 members, no head (§3a).
            void Camp(FactionSiteRecord site, string kind, RouteShape shape, float radius, int baseCount)
            {
                int count = baseCount + (int)(site.StableId % 2);
                var g = New(site, kind, shape, radius, shape == RouteShape.Loop ? 3 + (int)(site.StableId / 2 % 2) : 6, 2f, 4f);
                foreach (var slot in site.Slots.Where(s => s.BaseRank == FactionRank.RankAndFile).Take(count)) Enlist(g, site, slot);
            }

            // One lieutenant leads N rank and file on a road loop (§3a warband, §3c Army).
            void Ranked(FactionSiteRecord site, string kind, float radius, string role, int count, float on, float off)
            {
                var g = New(site, kind, RouteShape.Loop, radius, 4, on, off);
                Enlist(g, site, site.Slots.First(s => s.BaseRank == FactionRank.Lieutenant));
                foreach (var slot in site.Slots.Where(s => s.Role == role).Take(count)) Enlist(g, site, slot);
            }

            // Caravan k: a guard captain, 3 guards and 2 traders shuttling town -> post -> town (§3b). Large 2, Medium 1, Small 0.
            void Caravans(FactionSiteRecord town, FactionSitePlan plan, FactionSiteMapSize size)
            {
                var posts = plan.Sites.Where(s => s.Kind == FactionSiteKind.TradingPost)
                    .OrderBy(s => RoamingRoute.Dist(town.X, town.Z, s.X, s.Z)).ToList();
                if (RoamingFaults.Is("offsite")) posts = plan.Sites.Where(s => s.Kind == FactionSiteKind.Stronghold).ToList(); // planted
                int caravans = Math.Min(posts.Count, size == FactionSiteMapSize.Large ? 2 : size == FactionSiteMapSize.Medium ? 1 : 0);
                var captains = town.Slots.Where(s => s.BaseRank == FactionRank.Lieutenant)
                    .OrderBy(s => s.AnchorId == "lieutenant.caravan" ? 0 : s.AnchorId == "lieutenant.market" ? 1 : 2).ToList();
                var guards = town.Slots.Where(s => s.Role == "guard").ToList();
                var traders = town.Slots.Where(s => s.Background == "Trader").ToList();
                for (int k = 0; k < caravans; k++)
                {
                    var g = New(town, "Caravan", RouteShape.Shuttle, 0f, 0, 0f, 4f);
                    for (int p = 0; p < posts.Count; p++) g.Stops.Add((posts[(p + k) % posts.Count].X, posts[(p + k) % posts.Count].Z));
                    Enlist(g, town, captains[k]);
                    foreach (var slot in guards.Skip(3 * k).Take(3).Concat(traders.Skip(2 * k).Take(2))) Enlist(g, town, slot);
                }
            }

            RoamingGroup New(FactionSiteRecord site, string kind, RouteShape shape, float radius, int waypoints, float on, float off)
            {
                var g = new RoamingGroup
                {
                    Id = Groups.Count + 1, Kind = kind, FactionId = site.FactionId, HomeSiteId = site.StableId,
                    HomeX = site.X, HomeZ = site.Z, X = site.X, Z = site.Z, Shape = shape, Radius = radius,
                    Waypoints = waypoints, Roads = shape == RouteShape.Loop, Speed = Walk, DutyOnHours = on, DutyOffHours = off,
                };
                Groups.Add(g);
                return g;
            }

            void Enlist(RoamingGroup g, FactionSiteRecord site, FactionSlot slot)
            {
                int personId = ((768 + site.SiteIndex) << 20) | slot.SlotIndex;
                g.Alive.Add(personId);
                Strength[personId] = RankTierRoll.Strength(personId, Seed, slot.BaseTierId, slot.BaseRank) / 100f;
            }
        }

        // Stand-in for UMA Zombies' horde layer: seeded hordes of 20-200 wandering 800 m around a land centre clear of sites.
        static void AddHordes(Builder b, IFactionSiteTerrain t, FactionSitePlan plan, FactionSiteMapSize size, RoamingRoutes routes)
        {
            int count = size == FactionSiteMapSize.Large ? 12 : size == FactionSiteMapSize.Medium ? 7 : 4;
            ulong s = (ulong)(uint)b.Seed * 0xD1B54A32D192ED03UL;
            for (int h = 0; h < count; h++)
            {
                if (!TryCentre(t, plan, routes, ref s, out float x, out float z)) continue;
                float aggression = 0.8f + 0.4f * (RoamingEncounterRules.Next(ref s) % 1000) / 1000f;
                int members = 20 + (int)(RoamingEncounterRules.Next(ref s) % 181);
                var g = new RoamingGroup
                {
                    Id = b.Groups.Count + 1, Kind = "Horde", FactionId = FactionIds.ZombieHorde, HomeX = x, HomeZ = z, X = x, Z = z,
                    Shape = RouteShape.Wander, Radius = HordeRadius, Waypoints = 5, Speed = HordeSpeed,
                    DutyOnHours = float.PositiveInfinity, DutyOffHours = 0f,
                };
                float each = RoamingEncounterRules.HordeStrength(1, aggression);
                for (int m = 0; m < members; m++)
                {
                    int id = -(h * 1000 + m + 1);
                    g.Alive.Add(id);
                    b.Strength[id] = each;
                }
                b.Groups.Add(g);
            }
        }

        static bool TryCentre(IFactionSiteTerrain t, FactionSitePlan plan, RoamingRoutes routes, ref ulong s, out float x, out float z)
        {
            for (int k = 0; k < 200; k++)
            {
                x = t.MinX + t.SizeMeters * (RoamingEncounterRules.Next(ref s) % 10000) / 10000f;
                z = t.MinZ + t.SizeMeters * (RoamingEncounterRules.Next(ref s) % 10000) / 10000f;
                float cx = x, cz = z;
                if (routes.OnGround(x, z) && plan.Sites.All(site => RoamingRoute.Dist(site.X, site.Z, cx, cz) >= HordeSiteClearance)) return true;
            }
            x = z = 0f;
            return false;
        }
    }
}
