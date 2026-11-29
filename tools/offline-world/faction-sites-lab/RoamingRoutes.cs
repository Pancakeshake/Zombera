// Scope: F5 roaming harness route builder: seeded loops, wanders and shuttles on valid ground (roaming groups design §2-§3).
using System;
using System.Collections.Generic;
using Zombera.Factions;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    sealed class RoamingRoutes
    {
        public const float SegmentStep = 7f; // under half the 15 m hydrology cell, so no water cell is stepped over
        const float BridgeRoadMetres = 10f; // a road cell: bridges cross rivers; 15 m cells sit up to 10.6 m off a centreline
        const float RoadSnapMax = 400f;
        const int Tries = 16;

        readonly IFactionSiteTerrain _t;
        readonly int _seed;
        readonly Dictionary<int, RoamingRoute> _fixed = new();
        readonly Dictionary<(float, float, float, float), List<(float X, float Z)>> _legs = new();

        public RoamingRoutes(IFactionSiteTerrain terrain, int seed)
        {
            _t = terrain;
            _seed = seed;
        }

        /// <summary>Valid ground: land inside the map, or a road cell (bridges cross rivers).</summary>
        public bool OnGround(float x, float z)
        {
            if (x < _t.MinX || z < _t.MinZ || x > _t.MinX + _t.SizeMeters || z > _t.MinZ + _t.SizeMeters) return false;
            var g = _t.Sample(x, z);
            return g.IsLand || g.RoadDistance <= BridgeRoadMetres;
        }

        public bool SegmentOnGround(float ax, float az, float bx, float bz)
        {
            int steps = 1 + (int)(RoamingRoute.Dist(ax, az, bx, bz) / SegmentStep);
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                if (!OnGround(ax + t * (bx - ax), az + t * (bz - az))) return false;
            }
            return true;
        }

        /// <summary>The route for the group's current shift. Loops are fixed; wanders and shuttles change per shift.</summary>
        public RoamingRoute ForShift(RoamingGroup g)
        {
            RoamingRoute route = g.Shape switch
            {
                RouteShape.Loop => _fixed.TryGetValue(g.Id, out var r) ? r : _fixed[g.Id] = Ring(g, 0),
                RouteShape.Wander => Ring(g, g.Shift),
                _ => Shuttle(g, g.Shift),
            };
            if (RoamingFaults.Is("water") && g.Id == 1 && route.Count > 2)
            {
                route.X[1] = _t.MinX + 20f; // planted: a waypoint in the ocean ring
                route.Z[1] = _t.MinZ + 20f;
                route.Close();
            }
            return route;
        }

        RoamingRoute Ring(RoamingGroup g, int shift)
        {
            ulong s = Stream(g.Id, shift);
            var r = new RoamingRoute();
            r.Add(g.HomeX, g.HomeZ);
            float px = g.HomeX, pz = g.HomeZ;
            for (int i = 0; i < g.Waypoints; i++)
            {
                if (!TryWaypoint(g, i, ref s, px, pz, out float x, out float z)) continue;
                r.Add(x, z);
                px = x;
                pz = z;
            }
            while (r.Count > 1 && !SegmentOnGround(r.X[r.Count - 1], r.Z[r.Count - 1], g.HomeX, g.HomeZ))
            {
                r.X.RemoveAt(r.Count - 1); // drop waypoints until the walk home is on ground
                r.Z.RemoveAt(r.Z.Count - 1);
            }
            if (r.Count == 1) return OutAndBack(g, s);
            r.Add(g.HomeX, g.HomeZ);
            return r.Close();
        }

        // Home is cut off from every straight leg (an island, a river bend): out to one point and back along an A* path.
        RoamingRoute OutAndBack(RoamingGroup g, ulong s)
        {
            var r = new RoamingRoute();
            r.Add(g.HomeX, g.HomeZ);
            for (int k = 0; k < Tries && r.Count == 1; k++)
            {
                RawPoint(g, 0, ref s, out float x, out float z);
                if (!OnGround(x, z)) continue;
                Leg(r, g.HomeX, g.HomeZ, x, z);
                for (int i = 1; i < r.Count; i++)
                    if (RoamingRoute.Dist(g.HomeX, g.HomeZ, r.X[i], r.Z[i]) > g.Radius)
                    {
                        r.X.RemoveRange(1, r.Count - 1); // the path leaves the group's range
                        r.Z.RemoveRange(1, r.Z.Count - 1);
                    }
            }
            for (int i = r.Count - 2; i >= 0; i--) r.Add(r.X[i], r.Z[i]);
            return r.Close();
        }

        void RawPoint(RoamingGroup g, int i, ref ulong s, out float x, out float z)
        {
            double angle = g.Shape == RouteShape.Loop
                ? 2 * Math.PI * (i + Unit(ref s) * 0.6 - 0.3) / g.Waypoints
                : 2 * Math.PI * Unit(ref s);
            float d = g.Radius * (float)(0.35 + 0.65 * Unit(ref s));
            x = g.HomeX + d * (float)Math.Sin(angle);
            z = g.HomeZ + d * (float)Math.Cos(angle);
        }

        bool TryWaypoint(RoamingGroup g, int i, ref ulong s, float px, float pz, out float x, out float z)
        {
            for (int k = 0; k < Tries; k++)
            {
                RawPoint(g, i, ref s, out x, out z);
                if (g.Roads && Snapped(x, z, out float rx, out float rz) && Fits(g, px, pz, rx, rz))
                {
                    x = rx;
                    z = rz;
                    return true;
                }
                if (Fits(g, px, pz, x, z)) return true; // off-road fallback
            }
            x = z = 0f;
            return false;
        }

        bool Fits(RoamingGroup g, float px, float pz, float x, float z) =>
            RoamingRoute.Dist(g.HomeX, g.HomeZ, x, z) <= g.Radius
            && SegmentOnGround(px, pz, x, z);

        bool Snapped(float x, float z, out float rx, out float rz)
        {
            var g = _t.Sample(x, z);
            float b = g.RoadBearingDegrees * (MathF.PI / 180f);
            rx = x + g.RoadDistance * MathF.Sin(b);
            rz = z + g.RoadDistance * MathF.Cos(b);
            return g.RoadDistance <= RoadSnapMax;
        }

        /// <summary>Town -> post -> town. Straight when the line is on ground, else an A* path over ground (roads cheaper).</summary>
        RoamingRoute Shuttle(RoamingGroup g, int shift)
        {
            var r = new RoamingRoute { DwellSeconds = 3600f };
            r.Add(g.HomeX, g.HomeZ);
            for (int k = 0; k < g.Stops.Count && r.Count == 1; k++)
            {
                var stop = g.Stops[(shift + k) % g.Stops.Count];
                Leg(r, g.HomeX, g.HomeZ, stop.X, stop.Z);
            }
            if (r.Count == 1) return r.Close(); // no reachable post: the caravan stays home
            r.DwellPoint = r.Count - 1;
            for (int i = r.Count - 2; i >= 0; i--) r.Add(r.X[i], r.Z[i]);
            return r.Close();
        }

        void Leg(RoamingRoute r, float ax, float az, float bx, float bz)
        {
            var key = (ax, az, bx, bz);
            if (!_legs.TryGetValue(key, out var path))
                _legs[key] = path = SegmentOnGround(ax, az, bx, bz)
                    ? new List<(float X, float Z)> { (ax, az), (bx, bz) }
                    : new RoamingPathfinder(_t, this).Find(ax, az, bx, bz);
            if (path == null) return; // unreachable post: the shuttle tries the next one
            for (int i = 1; i < path.Count; i++) r.Add(path[i].X, path[i].Z);
        }

        ulong Stream(int groupId, int shift) =>
            (ulong)(uint)_seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)groupId << 32 ^ (ulong)(uint)shift * 0xBF58476D1CE4E5B9UL;

        static double Unit(ref ulong s) => (RoamingEncounterRules.Next(ref s) >> 11) * (1.0 / (1UL << 53));
    }
}
