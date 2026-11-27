using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private const float TwoPi = 6.28318530718f;
        private float[] _blob;
        private float[] _edge;
        private float[] _d;
        private float[] _arterials;
        private int _coreX;
        private int _coreZ;

        private void PlanZones(int layoutSeed)
        {
            var rng = new System.Random(layoutSeed);
            var amp = new float[4];
            var phase = new float[4];
            for (var k = 0; k < 4; k++)
            {
                amp[k] = 0.04f + (float)rng.NextDouble() * 0.05f;
                phase[k] = (float)rng.NextDouble() * TwoPi;
            }

            ComputeBlob(amp, phase);
            ComputeInside();
            ComputeEdge();
            PickCore();
            ComputeDistance();
            FillHousing();
            PlaceIndustry();
            var arterials = PlaceArterials(rng, out var halfWidth);
            _arterials = arterials;
            PaintCommercial(arterials, halfWidth);
            for (var i = 0; i < _zone.Length; i++)
                if (_inside[i] && _d[i] > 0.14f && _d[i] < 0.24f)
                    _zone[i] = CityZoneKind.Mixed;
            for (var i = 0; i < _zone.Length; i++)
                if (_inside[i] && _d[i] <= 0.14f)
                    _zone[i] = CityZoneKind.Core;
            PlaceParks(rng);
            PlaceCivic(arterials);
        }

        private void ComputeBlob(float[] amp, float[] phase)
        {
            var count = _cols * _rows;
            _blob = new float[count];
            var a = Mathf.Max(0.001f, _pad.width * 0.5f);
            var b = Mathf.Max(0.001f, _pad.height * 0.5f);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                var dx = point.x - _center.x;
                var dz = point.y - _center.y;
                var theta = Mathf.Atan2(dz, dx);
                var wobble = 0f;
                for (var k = 0; k < 4; k++)
                    wobble += amp[k] * Mathf.Sin((k + 2) * theta + phase[k]);
                var radial = Mathf.Sqrt(dx * dx + dz * dz);
                var cosine = Mathf.Cos(theta);
                var sine = Mathf.Sin(theta);
                var reach = Mathf.Sqrt(b * cosine * b * cosine + a * sine * a * sine);
                // A square pad has no site half-extents; the 0.95 keeps the blob a little inside it.
                var edge = 0.95f * a * b / Mathf.Max(reach, 0.001f) * (1f + wobble);
                _blob[lz * _cols + lx] = radial / Mathf.Max(edge, 0.001f);
            }
        }

        private void ComputeInside()
        {
            _insideBeforeGrow = 0;
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                _inside[i] = _blob[i] <= 1f && InPad(_x0 + lx, _z0 + lz);
                if (_inside[i])
                    _insideBeforeGrow++;
            }

            if (_growToSea > 0f)
                CoastFill();
            if (_growToSea > 0f && _bayMeters > 0f)
                BayFill();
            DropClaimed();
            UpdateInsideBounds();
        }

        private void DropClaimed()
        {
            if (_claimed == null)
                return;
            for (var lz = 0; lz < _rows; lz++)
                for (var lx = 0; lx < _cols; lx++)
                    if (_claimed[_ground.Index(_x0 + lx, _z0 + lz)] && _inside[lz * _cols + lx])
                    {
                        _inside[lz * _cols + lx] = false;
                        _claimedHoles.Add(lz * _cols + lx);
                    }
        }

        private void ComputeEdge()
        {
            var count = _cols * _rows;
            _edge = new float[count];
            // P19 R14: a claimed hole (an earlier town, a town core) is not a city edge; the core and commerce bands measure to the plan's own rim.
            foreach (var hole in _claimedHoles)
                _inside[hole] = true;
            for (var i = 0; i < count; i++)
                _edge[i] = _inside[i] ? 1e9f : 0f;
            for (var pass = 0; pass < 1000; pass++)
            {
                var moved = SweepEdge(false);
                moved |= SweepEdge(true);
                if (!moved)
                    break;
            }
            foreach (var hole in _claimedHoles)
                _inside[hole] = false;
        }

        /// <summary>One chamfer sweep; returns true when any distance changed.</summary>
        private bool SweepEdge(bool backward)
        {
            var moved = false;
            var count = _cols * _rows;
            for (var n = 0; n < count; n++)
            {
                var i = backward ? count - 1 - n : n;
                if (!_inside[i])
                    continue;
                var lz = i / _cols;
                var lx = i - lz * _cols;
                var best = _edge[i];
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;
                    var nx = lx + dx;
                    var nz = lz + dz;
                    var neighbour = nx < 0 || nz < 0 || nx >= _cols || nz >= _rows
                        ? 0f : _edge[nz * _cols + nx];
                    var step = (dx == 0 || dz == 0 ? 1f : 1.41421356f) * _cell;
                    if (neighbour + step < best)
                        best = neighbour + step;
                }

                if (best < _edge[i])
                {
                    _edge[i] = best;
                    moved = true;
                }
            }

            return moved;
        }

        private void PickCore()
        {
            // The gentlest 600 m of dry ground in the inner 40%; a tie keeps the most central spot.
            var radius = Mathf.Max(1, Mathf.RoundToInt(300f / _cell));
            var best = float.MaxValue;
            var bestDistance = float.MaxValue;
            _coreX = Mathf.Clamp(Mathf.FloorToInt((_center.x - _ground.OriginXZ.x) / _cell), _x0, _x0 + _cols - 1);
            _coreZ = Mathf.Clamp(Mathf.FloorToInt((_center.y - _ground.OriginXZ.y) / _cell), _z0, _z0 + _rows - 1);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (!_inside[i] || _blob[i] >= 0.4f || _water[i])
                    continue;
                var score = WindowMean(lx, lz, radius);
                var distance = Vector2.Distance(_ground.CellCenterXZ(_x0 + lx, _z0 + lz), _center);
                if (score > best + 1e-6f || score > best - 1e-6f && distance >= bestDistance)
                    continue;
                best = score;
                bestDistance = distance;
                _coreX = _x0 + lx;
                _coreZ = _z0 + lz;
            }
        }

        private float WindowMean(int lx, int lz, int radius)
        {
            var sum = 0f;
            var hits = 0;
            for (var dz = -radius; dz <= radius; dz++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                var nz = lz + dz;
                var nx = lx + dx;
                if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                    continue;
                sum += _steep[nz * _cols + nx];
                hits++;
            }

            return hits > 0 ? sum / hits : float.MaxValue;
        }

        private void ComputeDistance()
        {
            var count = _cols * _rows;
            _d = new float[count];
            var core = _ground.CellCenterXZ(_coreX, _coreZ);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (!_inside[i])
                    continue;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                var radial = Vector2.Distance(point, core);
                _d[i] = radial / Mathf.Max(radial + _edge[i], 0.001f);
            }
        }

        private void FillHousing()
        {
            for (var i = 0; i < _zone.Length; i++)
            {
                if (!_inside[i])
                    continue;
                var zone = _d[i] <= 0.55f ? CityZoneKind.Dense : CityZoneKind.Low;
                if (_steep[i] > GradeOf(zone))
                    zone = CityZoneKind.Terraced;
                _zone[i] = zone;
            }
        }

        private float HighwayAngle()
        {
            var core = _ground.CellCenterXZ(_coreX, _coreZ);
            return Mathf.Atan2(_highway.y - core.y, _highway.x - core.x);
        }

        private void PlaceIndustry()
        {
            var highway = HighwayAngle();
            var best = float.MaxValue;
            var bestAngle = 0f;
            for (var k = 1; k <= 3; k++)
            for (var s = -1; s <= 1; s += 2)
            {
                var angle = highway + s * k * 0.4f;
                var sum = 0f;
                var hits = 0;
                for (var i = 0; i < _zone.Length; i++)
                    if (Outer(i) && AngleGap(i, angle) < 0.5f)
                    {
                        sum += _steep[i];
                        hits++;
                    }

                if (hits == 0 || sum / hits >= best)
                    continue;
                best = sum / hits;
                bestAngle = angle;
            }

            if (best == float.MaxValue)
                return;
            for (var i = 0; i < _zone.Length; i++)
                if (Outer(i) && AngleGap(i, bestAngle) < 0.5f)
                    _zone[i] = ServedIndustryCell(i) ? CityZoneKind.Industry : CityZoneKind.Reserve;
        }

        private float[] PlaceArterials(System.Random rng, out float halfWidth)
        {
            var count = _siteType == CitySiteType.Metropolis ? 5 : 4;
            halfWidth = _siteType == CitySiteType.Metropolis ? 60f : 45f;
            var highway = HighwayAngle();
            var angles = new float[count];
            for (var i = 0; i < count; i++)
            {
                var jitter = i == 0 ? 0f : (float)(rng.NextDouble() * 0.5 - 0.25);
                angles[i] = highway + TwoPi * i / count + jitter;
            }

            return angles;
        }

        private void PaintCommercial(float[] angles, float halfWidth)
        {
            var core = _ground.CellCenterXZ(_coreX, _coreZ);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (!_inside[i] || _d[i] <= 0.15f || _d[i] >= 0.85f)
                    continue;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                var dx = point.x - core.x;
                var dz = point.y - core.y;
                foreach (var angle in angles)
                {
                    var along = dx * Mathf.Cos(angle) + dz * Mathf.Sin(angle);
                    var across = Mathf.Abs(-dx * Mathf.Sin(angle) + dz * Mathf.Cos(angle));
                    if (along <= 0f || across >= halfWidth)
                        continue;
                    _zone[i] = CityZoneKind.Commercial;
                    break;
                }
            }
        }

        private void PlaceParks(System.Random rng)
        {
            var homes = new List<int>();
            for (var i = 0; i < _zone.Length; i++)
                if (_inside[i] && (_zone[i] == CityZoneKind.Low || _zone[i] == CityZoneKind.Dense ||
                                   _zone[i] == CityZoneKind.Terraced))
                    homes.Add(i);
            if (homes.Count == 0)
                return;
            var areaKm2 = _inside.Length == 0 ? 0f : CountInside() * _cell * _cell / 1e6f;
            var discs = (int)(areaKm2 * 0.8f);
            for (var d = 0; d < discs; d++)
            {
                var i = homes[rng.Next(homes.Count)];
                var lz = i / _cols;
                var lx = i - lz * _cols;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                PaintDisc(point.x, point.y, 90f + (float)rng.NextDouble() * 70f, CityZoneKind.Park, true);
            }
        }

        private int CountInside()
        {
            var count = 0;
            for (var i = 0; i < _inside.Length; i++)
                if (_inside[i])
                    count++;
            return count;
        }

        private void PlaceCivic(float[] arterials)
        {
            for (var a = 0; a < arterials.Length; a++)
            {
                if (a % 2 != 0)
                    continue;
                var best = float.MaxValue;
                var at = -1;
                for (var i = 0; i < _zone.Length; i++)
                {
                    if (!_inside[i] || AngleGap(i, arterials[a]) >= 0.05f)
                        continue;
                    var score = Mathf.Abs(_d[i] - 0.55f);
                    if (score >= best)
                        continue;
                    best = score;
                    at = i;
                }

                if (at < 0)
                    continue;
                var lz = at / _cols;
                var lx = at - lz * _cols;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                PaintDisc(point.x, point.y, 70f, CityZoneKind.Civic, true);
            }

            var core = _ground.CellCenterXZ(_coreX, _coreZ);
            var highway = HighwayAngle();
            PaintDisc(core.x + 120f * Mathf.Cos(highway + Mathf.PI),
                core.y + 120f * Mathf.Sin(highway + Mathf.PI), 80f, CityZoneKind.Civic, true);
        }

        private void PaintDisc(float x, float z, float radius, CityZoneKind zone, bool insideOnly)
        {
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (insideOnly && !_inside[i])
                    continue;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                if (Vector2.Distance(point, new Vector2(x, z)) < radius)
                    _zone[i] = zone;
            }
        }

        private const float IndustryDepthMeters = 300f;
        private const float IndustryHighwayReachMeters = 400f;

        /// <summary>P16 R6: an estate adjoins the town or the highway entry; the far rim of the wedge is left as reserve
        /// (as housing it put houses on the steep fringe: steepBuildings rose in the cities themselves).</summary>
        private bool ServedIndustryCell(int i)
        {
            var lz = i / _cols;
            var lx = i - lz * _cols;
            if (Vector2.Distance(_ground.CellCenterXZ(_x0 + lx, _z0 + lz), _highway) <= IndustryHighwayReachMeters)
                return true;
            var reach = Mathf.CeilToInt(IndustryDepthMeters / _cell);
            for (var nz = Mathf.Max(0, lz - reach); nz <= Mathf.Min(_rows - 1, lz + reach); nz++)
            for (var nx = Mathf.Max(0, lx - reach); nx <= Mathf.Min(_cols - 1, lx + reach); nx++)
            {
                var n = nz * _cols + nx;
                if (_inside[n] && _d[n] <= 0.6f && !_water[n])
                    return true;
            }

            return false;
        }

        private bool Outer(int i) => _inside[i] && _d[i] > 0.6f && !_water[i];

        private float AngleGap(int i, float angle)
        {
            var lz = i / _cols;
            var lx = i - lz * _cols;
            var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
            var core = _ground.CellCenterXZ(_coreX, _coreZ);
            var theta = Mathf.Atan2(point.y - core.y, point.x - core.x);
            return Mathf.Abs(Mathf.Repeat(theta - angle + Mathf.PI, TwoPi) - Mathf.PI);
        }
    }
}
