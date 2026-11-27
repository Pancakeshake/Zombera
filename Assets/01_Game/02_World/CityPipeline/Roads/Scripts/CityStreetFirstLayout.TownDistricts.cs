using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // R62: a town's suburb land is split into a few districts. Every district occupies one
    // quarter-turn of the town module, so its pieces are packed edge to edge in that frame; the
    // smoothed 180 m slope direction chooses the quarter-turn, and no piece straddles two of them.
    public static partial class CityStreetFirstLayout
    {
        private const int TownCellReach = 10;
        private const float TownDistrictSpreadDegrees = 45f;

        private sealed class TownCell
        {
            public int Gu;
            public int Gv;
            public Vector2 Corner;
            public Vector2 Centre;
            public float Slope;
            public Vector2 Uphill;
            public int Rotation;
        }

        private sealed class TownDistrict
        {
            public int Id;
            public int Rotation;
            public Vector2 AxisU;
            public Vector2 AxisV;
            public float Slope;
            public Vector2 Uphill;
            public string Band;
            public float Spread;
            public readonly List<TownCell> Cells = new();
            public int Pieces;
        }

        /// <summary>
        ///     Candidate 60 m cells on the town module, grouped by smoothed slope direction into at
        ///     most four districts (one per quarter-turn of the module).
        /// </summary>
        private static List<TownDistrict> BuildTownDistricts(Surface surface, Vector2 center, Vector2 u,
            Vector2 v, Rect core, out Dictionary<long, TownCell> cells)
        {
            var found = new List<TownCell>();
            var byKey = new Dictionary<long, TownCell>();
            var coreReach = Expanded(core, 10f);
            for (var gu = -TownCellReach; gu <= TownCellReach; gu++)
            for (var gv = -TownCellReach; gv <= TownCellReach; gv++)
            {
                var corner = center + u * (gu * TownModuleMeters) + v * (gv * TownModuleMeters);
                var centre = corner;
                var distance = Vector2.Distance(centre, center);
                if (distance < TownSuburbNearMeters || distance > TownSuburbFarMeters)
                    continue;
                if (coreReach.Contains(centre) || !surface.InRegion(centre))
                    continue;
                if (!TownPointOk(surface, centre) || surface.StateAt(centre) != 1)
                    continue;
                var slope = MeasureTownSlope(surface, centre, out var uphill);
                var cell = new TownCell
                {
                    Gu = gu, Gv = gv, Corner = corner, Centre = centre, Slope = slope,
                    Uphill = uphill, Rotation = TownQuarter(uphill, v)
                };
                found.Add(cell);
                byKey[TownCellKey(gu, gv)] = cell;
            }

            var districts = new List<TownDistrict>();
            var byRotation = new TownDistrict[4];
            for (var i = 0; i < found.Count; i++)
            {
                var cell = found[i];
                var district = byRotation[cell.Rotation];
                if (district == null)
                {
                    district = new TownDistrict { Id = districts.Count, Rotation = cell.Rotation };
                    TownDistrictAxes(cell.Rotation, u, v, out district.AxisU, out district.AxisV);
                    byRotation[cell.Rotation] = district;
                    districts.Add(district);
                }

                district.Cells.Add(cell);
            }

            for (var d = 0; d < districts.Count; d++)
            {
                var district = districts[d];
                var gx = 0f;
                var gz = 0f;
                var slope = 0f;
                for (var i = 0; i < district.Cells.Count; i++)
                {
                    var cell = district.Cells[i];
                    if (cell.Slope < 1f)
                        continue;
                    gx += cell.Uphill.x * cell.Slope;
                    gz += cell.Uphill.y * cell.Slope;
                    slope += cell.Slope;
                }

                slope /= district.Cells.Count;
                district.Slope = slope;
                district.Band = TownBand(slope);
                var gradient = new Vector2(gx, gz);
                district.Uphill = gradient.sqrMagnitude < 1e-6f ? Vector2.up : gradient.normalized;
                var spread = 0f;
                for (var i = 0; i < district.Cells.Count; i++)
                {
                    var cell = district.Cells[i];
                    if (cell.Slope < 1f)
                        continue;
                    spread = Mathf.Max(spread, Mathf.Abs(Mathf.DeltaAngle(
                        Mathf.Atan2(cell.Uphill.y, cell.Uphill.x) * Mathf.Rad2Deg,
                        Mathf.Atan2(district.Uphill.y, district.Uphill.x) * Mathf.Rad2Deg)));
                }

                district.Spread = Mathf.Min(TownDistrictSpreadDegrees, spread);
                // The real district direction, not a snapped quarter: a large piece laid 60 degrees
                // across its own fall line cannot hold B2 however gentle the smoothed band is.
                district.AxisV = slope >= 1f && gradient.sqrMagnitude > 1e-6f
                    ? gradient.normalized
                    : QuarterAxis(district.Rotation, v);
                district.AxisU = new Vector2(district.AxisV.y, -district.AxisV.x);
                district.Cells.Sort((a, b) =>
                    Vector2.Distance(a.Centre, center).CompareTo(Vector2.Distance(b.Centre, center)));
            }

            districts.Sort((a, b) => Vector2.Distance(a.Cells[0].Centre, center)
                .CompareTo(Vector2.Distance(b.Cells[0].Centre, center)));
            for (var d = 0; d < districts.Count; d++)
                districts[d].Id = d;
            cells = byKey;
            return districts;
        }

        /// <summary>The quarter-turn of the town module whose +v is closest to the smoothed uphill.</summary>
        private static int TownQuarter(Vector2 uphill, Vector2 moduleV)
        {
            var best = 0;
            var bestDot = -2f;
            for (var turn = 0; turn < 4; turn++)
            {
                var axis = QuarterAxis(turn, moduleV);
                var dot = Vector2.Dot(uphill, axis);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = turn;
                }
            }

            return best;
        }

        private static Vector2 QuarterAxis(int turn, Vector2 moduleV) => turn switch
        {
            0 => moduleV,
            1 => new Vector2(moduleV.y, -moduleV.x),
            2 => -moduleV,
            _ => new Vector2(-moduleV.y, moduleV.x)
        };

        private static void TownDistrictAxes(int rotation, Vector2 u, Vector2 v, out Vector2 axisU,
            out Vector2 axisV)
        {
            axisV = QuarterAxis(rotation, v);
            axisU = new Vector2(axisV.y, -axisV.x);
            // A quarter-turn of v about the module is also a sign swap of u and v; keep the axes
            // exact so cell corners stay on the 60 m module instead of drifting by float noise.
            _ = u;
        }

        private static long TownCellKey(int gu, int gv) =>
            ((long)(gu + 64) << 32) ^ (uint)(gv + 64);
    }
}
