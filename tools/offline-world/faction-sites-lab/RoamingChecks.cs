// Scope: F5 roaming harness checks, independent of the sim: valid ground, own-faction sites, stuck groups,
// headcount conservation and hostility. Determinism and save/reload parity are compared in Program.Roaming.
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Factions;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    sealed class RoamingChecks
    {
        const int StuckTicks = 60;
        const int PositionEvery = 10;

        readonly RoamingRoutes _routes;
        readonly FactionSitePlan _plan;
        readonly Dictionary<string, int> _initial = new();
        readonly HashSet<int> _dead = new();
        readonly HashSet<RoamingRoute> _seenRoutes = new();
        readonly Dictionary<int, (float X, float Z, int Stuck, long LastHome)> _track = new();
        readonly HashSet<int> _wentOut = new();

        public readonly Dictionary<string, int> FailCounts = new();
        public readonly List<string> Fails = new();
        public int FactionFights, HordeFights;

        public RoamingChecks(RoamingRoutes routes, FactionSitePlan plan, IEnumerable<RoamingGroup> groups)
        {
            _routes = routes;
            _plan = plan;
            foreach (var g in groups) _initial[g.FactionId] = _initial.GetValueOrDefault(g.FactionId) + g.Alive.Count;
        }

        public void Attach(RoamingSim sim)
        {
            sim.Died += OnDied;
            sim.Fought += OnFought;
        }

        void Fail(string check, string message)
        {
            FailCounts[check] = FailCounts.GetValueOrDefault(check) + 1;
            if (Fails.Count < 20) Fails.Add(check + ": " + message);
        }

        void OnDied(RoamingGroup g, int id, bool turned)
        {
            if (!_dead.Add(id)) Fail("conservation", $"person {id} died twice");
        }

        void OnFought(RoamingGroup a, RoamingGroup b)
        {
            var relation = FactionRelations.Get(a.FactionId, b.FactionId);
            if (relation != FactionRelation.Hostile) Fail("hostility", $"{a.Kind}#{a.Id} ({a.FactionId}) fought {b.Kind}#{b.Id} ({b.FactionId}): {relation}");
            if (a.FactionId == FactionIds.ZombieHorde || b.FactionId == FactionIds.ZombieHorde) HordeFights++;
            else FactionFights++;
        }

        public void AfterStep(RoamingSim sim)
        {
            foreach (var g in sim.Groups)
            {
                if (_seenRoutes.Add(g.Route)) CheckRoute(g);
                Track(sim.Tick, g);
                if (g.Active && sim.Tick % PositionEvery == 0 && !OnGroundNear(g.X, g.Z))
                    Fail("ground", $"{g.Kind}#{g.Id} off ground at ({g.X:F0},{g.Z:F0}) tick {sim.Tick}");
            }
            if (sim.Tick % RoamingSim.TicksPerDay == 0) Conservation(sim);
        }

        // Legs are sampled every 7 m, so a position may clip the corner of a 15 m water cell between two samples.
        bool OnGroundNear(float x, float z)
        {
            const float h = RoamingRoutes.SegmentStep;
            return _routes.OnGround(x, z) || _routes.OnGround(x + h, z) || _routes.OnGround(x - h, z)
                || _routes.OnGround(x, z + h) || _routes.OnGround(x, z - h);
        }

        void Track(long tick, RoamingGroup g)
        {
            var (x, z, stuck, lastHome) = _track.TryGetValue(g.Id, out var t) ? t : (g.X, g.Z, 0, 0L);
            bool moving = g.Active && g.DwellLeft <= 0f;
            stuck = moving && RoamingRoute.Dist(x, z, g.X, g.Z) < 1f ? stuck + 1 : 0;
            if (stuck == StuckTicks) Fail("stuck", $"{g.Kind}#{g.Id} has not moved for {StuckTicks} ticks at tick {tick}");
            if (g.Active) _wentOut.Add(g.Id);
            if (g.State != GroupState.OutOnRoute && g.State != GroupState.Returning) lastHome = tick;
            if (g.FactionId != FactionIds.ZombieHorde && tick - lastHome == RoamingSim.TicksPerDay)
                Fail("stuck", $"{g.Kind}#{g.Id} not home for a game day at tick {tick}");
            _track[g.Id] = (g.X, g.Z, stuck, lastHome);
        }

        void CheckRoute(RoamingGroup g)
        {
            var r = g.Route;
            for (int i = 1; i < r.Count; i++)
                if (!_routes.SegmentOnGround(r.X[i - 1], r.Z[i - 1], r.X[i], r.Z[i]))
                    Fail("ground", $"{g.Kind}#{g.Id} route leg {i} crosses water or leaves the map");
            if (g.FactionId == FactionIds.ZombieHorde) return;
            var home = _plan.Sites.FirstOrDefault(s => s.StableId == g.HomeSiteId);
            if (home == null || home.FactionId != g.FactionId) Fail("own-sites", $"{g.Kind}#{g.Id} home is not a {g.FactionId} site");
            if (g.Shape == RouteShape.Shuttle) CheckShuttle(g, r);
            else if (Enumerable.Range(0, r.Count).Any(i => RoamingRoute.Dist(g.HomeX, g.HomeZ, r.X[i], r.Z[i]) > g.Radius + 1f))
                Fail("own-sites", $"{g.Kind}#{g.Id} route leaves its {g.Radius:F0} m range");
        }

        void CheckShuttle(RoamingGroup g, RoamingRoute r)
        {
            if (r.DwellPoint < 0) return;
            float x = r.X[r.DwellPoint], z = r.Z[r.DwellPoint];
            bool own = _plan.Sites.Any(s => s.FactionId == g.FactionId && s.StableId != g.HomeSiteId && RoamingRoute.Dist(s.X, s.Z, x, z) < 1f);
            if (!own) Fail("own-sites", $"{g.Kind}#{g.Id} shuttles to ({x:F0},{z:F0}), not one of its faction's sites");
        }

        void Conservation(RoamingSim sim)
        {
            foreach (var (faction, initial) in _initial)
            {
                int alive = sim.Groups.Where(g => g.FactionId == faction).Sum(g => g.Alive.Count);
                int lost = sim.Dead.GetValueOrDefault(faction) + sim.Turned.GetValueOrDefault(faction);
                if (alive < 0 || alive + lost != initial)
                    Fail("conservation", $"{faction}: alive {alive} + lost {lost} != {initial} on day {sim.Tick / RoamingSim.TicksPerDay}");
            }
            foreach (var g in sim.Groups)
                foreach (int id in g.Alive.Where(_dead.Contains))
                    Fail("conservation", $"dead person {id} is alive again in {g.Kind}#{g.Id}");
        }

        /// <summary>End of run: every human group that has a route must have gone out at least once.</summary>
        public void Finish(RoamingSim sim)
        {
            foreach (var g in sim.Groups.Where(g => g.FactionId != FactionIds.ZombieHorde && !_wentOut.Contains(g.Id)))
                Fail("stuck", $"{g.Kind}#{g.Id} never left home");
        }
    }
}
