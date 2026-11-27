// CityZonePlan.Bridges: bridgeable sea, arterials to cut-off land and bridge street runs (streets v3).
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private const float MinBridgePieceHectares = 5f;
        private bool[] _bridge;

        /// <summary>Sea within half the bay width of a shore is shallow enough to bridge.</summary>
        private bool IsBridgeCell(int lx, int lz)
        {
            if (_bayMeters <= 0f)
                return false;
            _bridge ??= BridgeMask();
            return _bridge[lz * _cols + lx];
        }

        private bool[] BridgeMask()
        {
            var sea = SeaMask();
            var toShore = EdgeDistance(sea);
            var limit = _bayMeters * 0.5f;
            var bridge = new bool[sea.Length];
            for (var i = 0; i < sea.Length; i++)
                bridge[i] = sea[i] && toShore[i] <= limit && BetweenShores(sea, i);
            return bridge;
        }

        // P9 R68: a deck crosses between two shores; sea with land on one side only is open coast
        // (P13-R40 s2: 10 zone-plan decks along the coast, seaBridgesOutsideInlets).
        private static readonly Vector2Int[] ShoreAxes = { new(1, 0), new(0, 1), new(1, 1), new(1, -1) };

        private bool BetweenShores(bool[] sea, int i)
        {
            var steps = Mathf.CeilToInt(_bayMeters / _cell);
            foreach (var axis in ShoreAxes)
            {
                if (ReachesLand(sea, i, axis, steps) && ReachesLand(sea, i, -axis, steps))
                    return true;
            }
            return false;
        }

        private bool ReachesLand(bool[] sea, int i, Vector2Int step, int steps)
        {
            int x = i % _cols, z = i / _cols;
            for (var s = 1; s <= steps; s++)
            {
                int nx = x + step.x * s, nz = z + step.y * s;
                if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                    return false;
                if (!sea[nz * _cols + nx])
                    return true;
            }
            return false;
        }

        /// <summary>Inside dry pieces the core cannot reach over dry ground: one arterial to each cheapest cell.</summary>
        private List<int> BridgeGoals(int core, float[] dist)
        {
            var count = _inside.Length;
            var land = new bool[count];
            for (var i = 0; i < count; i++)
                land[i] = _inside[i] && !_water[i];
            var reached = Flood4(Seed(core, land), land);
            var cutOff = new bool[count];
            for (var i = 0; i < count; i++)
                cutOff[i] = land[i] && !reached[i];
            var goals = new List<int>();
            foreach (var piece in Components4(cutOff))
            {
                if (piece.Count * _cell * _cell / 10000f < MinBridgePieceHectares)
                    continue;
                var best = -1;
                var bestDistance = float.PositiveInfinity;
                foreach (var i in piece)
                    if (dist[i] < bestDistance)
                        (best, bestDistance) = (i, dist[i]);
                if (best >= 0 && !float.IsPositiveInfinity(bestDistance))
                    goals.Add(best);
            }

            return goals;
        }

        private static bool[] Seed(int cell, bool[] mask)
        {
            var seed = new bool[mask.Length];
            if (cell >= 0 && cell < mask.Length)
                seed[cell] = true;
            return seed;
        }

        /// <summary>Each street splits into dry runs and runs whose segment midpoints lie on water.</summary>
        private List<OrganicStreet> SplitBridges(List<OrganicStreet> streets)
        {
            var split = new List<OrganicStreet>(streets.Count);
            for (var s = 0; s < streets.Count; s++)
                SplitStreet(streets[s], split);
            return split;
        }

        private void SplitStreet(OrganicStreet street, List<OrganicStreet> output)
        {
            var points = street.Points;
            if (points.Length < 2)
            {
                output.Add(street);
                return;
            }

            var first = 0;
            var wet = SegmentWet(points[0], points[1]);
            for (var p = 1; p < points.Length - 1; p++)
            {
                var next = SegmentWet(points[p], points[p + 1]);
                if (next == wet)
                    continue;
                output.Add(Run(points, first, p, street.Kind, wet));
                first = p;
                wet = next;
            }

            output.Add(Run(points, first, points.Length - 1, street.Kind, wet));
        }

        private bool SegmentWet(Vector2 a, Vector2 b) => _water[LocalCell((a + b) * 0.5f)];

        private static OrganicStreet Run(Vector2[] points, int first, int last, OrganicStreetKind kind, bool bridge)
        {
            var run = new Vector2[last - first + 1];
            System.Array.Copy(points, first, run, 0, run.Length);
            return new OrganicStreet { Points = run, Kind = kind, Bridge = bridge };
        }
    }
}
