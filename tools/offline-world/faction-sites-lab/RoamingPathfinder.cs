// Scope: F5 roaming harness: grid A* over valid ground for caravan legs (data movement needs no NavMesh); road cells cost less.
using System;
using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    sealed class RoamingPathfinder
    {
        const float Cell = 15f;
        const float Margin = 1500f;
        const float RoadMetres = 15f;
        const int Keep = 8;

        readonly IFactionSiteTerrain _t;
        readonly RoamingRoutes _routes;
        float _minX, _minZ;
        int _w, _h;
        sbyte[] _pass; // 0 unknown, -1 blocked, 1 ground, 2 road
        float[] _dist;
        int[] _from;

        public RoamingPathfinder(IFactionSiteTerrain terrain, RoamingRoutes routes)
        {
            _t = terrain;
            _routes = routes;
        }

        /// <summary>Waypoints from a to b on valid ground (both ends included), or null when b cannot be reached.</summary>
        public List<(float X, float Z)> Find(float ax, float az, float bx, float bz)
        {
            Grid(ax, az, bx, bz);
            int start = Index(ax, az), goal = Index(bx, bz);
            if (start < 0 || goal < 0 || Pass(start) <= 0 || Pass(goal) <= 0) return null;
            if (!_routes.SegmentOnGround(ax, az, X(start), Z(start)) || !_routes.SegmentOnGround(X(goal), Z(goal), bx, bz)) return null;
            var open = new PriorityQueue<int, float>();
            _dist[start] = 0f;
            open.Enqueue(start, Heuristic(start, goal));
            while (open.TryDequeue(out int c, out float priority))
            {
                if (c == goal) return Simplify(Trace(goal, ax, az, bx, bz));
                if (priority > _dist[c] + Heuristic(c, goal) + 0.01f) continue; // stale entry
                Expand(c, goal, open);
            }
            return null;
        }

        void Grid(float ax, float az, float bx, float bz)
        {
            _minX = Math.Max(_t.MinX, Math.Min(ax, bx) - Margin);
            _minZ = Math.Max(_t.MinZ, Math.Min(az, bz) - Margin);
            _w = 1 + (int)((Math.Min(_t.MinX + _t.SizeMeters, Math.Max(ax, bx) + Margin) - _minX) / Cell);
            _h = 1 + (int)((Math.Min(_t.MinZ + _t.SizeMeters, Math.Max(az, bz) + Margin) - _minZ) / Cell);
            _pass = new sbyte[_w * _h];
            _dist = new float[_w * _h];
            _from = new int[_w * _h];
            Array.Fill(_dist, float.PositiveInfinity);
            Array.Fill(_from, -1);
        }

        void Expand(int c, int goal, PriorityQueue<int, float> open)
        {
            int cx = c % _w, cz = c / _w;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    Relax(c, cx + dx, cz + dz, dx != 0 && dz != 0, goal, open);
        }

        void Relax(int c, int nx, int nz, bool diagonal, int goal, PriorityQueue<int, float> open)
        {
            if (nx < 0 || nz < 0 || nx >= _w || nz >= _h) return;
            int n = nz * _w + nx;
            if (n == c || Pass(n) <= 0) return;
            int cx = c % _w, cz = c / _w;
            if (diagonal && (Pass(cz * _w + nx) <= 0 || Pass(nz * _w + cx) <= 0)) return; // no corner cutting
            if (!_routes.SegmentOnGround(X(c), Z(c), X(n), Z(n))) return; // the grid is not the hydrology grid: test the edge itself
            float step = (diagonal ? 1.41421356f : 1f) * Cell * (Pass(n) == 2 ? 0.5f : 1f);
            float d = _dist[c] + step;
            if (d >= _dist[n]) return;
            _dist[n] = d;
            _from[n] = c;
            open.Enqueue(n, d + Heuristic(n, goal));
        }

        sbyte Pass(int i)
        {
            if (_pass[i] != 0) return _pass[i];
            float x = X(i), z = Z(i);
            _pass[i] = !_routes.OnGround(x, z) ? (sbyte)-1 : _t.Sample(x, z).RoadDistance <= RoadMetres ? (sbyte)2 : (sbyte)1;
            return _pass[i];
        }

        float X(int i) => _minX + (i % _w + 0.5f) * Cell;
        float Z(int i) => _minZ + (i / _w + 0.5f) * Cell;

        // Admissible: straight line at road cost.
        float Heuristic(int a, int b) => 0.5f * Cell * MathF.Sqrt(Sq(a % _w - b % _w) + Sq(a / _w - b / _w));

        static float Sq(int v) => v * (float)v;

        int Index(float x, float z)
        {
            int ix = (int)((x - _minX) / Cell), iz = (int)((z - _minZ) / Cell);
            return ix < 0 || iz < 0 || ix >= _w || iz >= _h ? -1 : iz * _w + ix;
        }

        List<(float X, float Z)> Trace(int goal, float ax, float az, float bx, float bz)
        {
            var cells = new List<(float, float)> { (bx, bz) }; // every edge, endpoints included, was tested on ground
            for (int c = goal; c >= 0; c = _from[c]) cells.Add((X(c), Z(c)));
            cells.Add((ax, az));
            cells.Reverse();
            return cells;
        }

        // Keep every 8th cell; where a shortcut leaves valid ground, keep every cell of that piece.
        List<(float X, float Z)> Simplify(List<(float X, float Z)> cells)
        {
            var kept = new List<(float X, float Z)> { cells[0] };
            for (int i = 0; i < cells.Count - 1;)
            {
                int j = Math.Min(i + Keep, cells.Count - 1);
                if (_routes.SegmentOnGround(cells[i].X, cells[i].Z, cells[j].X, cells[j].Z)) kept.Add(cells[j]);
                else
                    for (int k = i + 1; k <= j; k++) kept.Add(cells[k]);
                i = j;
            }
            return kept;
        }
    }
}
