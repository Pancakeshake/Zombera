using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private static readonly CityZoneKind[] NoStreet =
        {
            CityZoneKind.Outside, CityZoneKind.Water, CityZoneKind.Reserve, CityZoneKind.Park
        };

        /// <summary>Street direction per cell: contour, coast and radial doubled-angle blend, box-smoothed.</summary>
        private float[] DirectionField(System.Random rng)
        {
            var count = _inside.Length;
            var sea = new bool[count];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                sea[lz * _cols + lx] = IsSeaLocal(lx, lz);
            // R184p: EdgeDistance(sea) is depth into the sea and 0 on land, which zeroed the radial term.
            var seaDistance = DistanceTo(sea);
            // The gradient helpers index plan cells; WorldHeights spans the whole field.
            var heights = new float[count];
            for (var i = 0; i < count; i++) heights[i] = _shaped.WorldHeights[WorldIndex(i)];
            var core = CellWorld(_coreX - _x0, _coreZ - _z0);
            var ampX = RandomRange(rng, -0.35f, 0.35f);
            var ampZ = RandomRange(rng, -0.35f, 0.35f);
            var scaleX = RandomRange(rng, 500f, 900f);
            var scaleZ = RandomRange(rng, 500f, 900f);
            var phaseX = (float)rng.NextDouble() * 6.3f;
            var phaseZ = (float)rng.NextDouble() * 6.3f;
            var cosine = new float[count];
            var sine = new float[count];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                var point = CellWorld(lx, lz);
                var slope = SlopeOf(heights, lx, lz);
                var contour = Mathf.Atan2(GradientZ(heights, lx, lz),
                    GradientX(heights, lx, lz)) + Mathf.PI / 2f;
                var radial = Mathf.Atan2(point.y - core.y, point.x - core.x);
                var coast = Mathf.Atan2(GradientZ(seaDistance, lx, lz),
                    GradientX(seaDistance, lx, lz)) + Mathf.PI / 2f;
                var bend = ampX * Mathf.Sin(point.x / scaleX + phaseX) +
                           ampZ * Mathf.Sin(point.y / scaleZ + phaseZ);
                // Within ~100 m of the sea the shore sets the grain (streets parallel/perpendicular to it), not the slope.
                var wCoast = Mathf.Clamp01(1.5f - seaDistance[i] / 200f);
                var wContour = Mathf.Clamp01(slope / 0.08f) * (1f - wCoast);
                var wRadial = 1f - wContour - wCoast;
                cosine[i] = wContour * Mathf.Cos(2f * contour) + wCoast * Mathf.Cos(2f * coast) +
                            wRadial * Mathf.Cos(2f * (radial + bend));
                sine[i] = wContour * Mathf.Sin(2f * contour) + wCoast * Mathf.Sin(2f * coast) +
                          wRadial * Mathf.Sin(2f * (radial + bend));
            }

            cosine = BoxMean(cosine, 3);
            sine = BoxMean(sine, 3);
            var field = new float[count];
            for (var i = 0; i < count; i++)
                field[i] = 0.5f * Mathf.Atan2(sine[i], cosine[i]);
            return field;
        }

        private static float RandomRange(System.Random rng, float min, float max) =>
            min + (float)rng.NextDouble() * (max - min);

        private float SlopeOf(float[] heights, int lx, int lz)
        {
            var gx = GradientX(heights, lx, lz);
            var gz = GradientZ(heights, lx, lz);
            return Mathf.Sqrt(gx * gx + gz * gz);
        }

        private float GradientX(float[] values, int lx, int lz)
        {
            var xm = Mathf.Max(0, lx - 1);
            var xp = Mathf.Min(_cols - 1, lx + 1);
            var span = Mathf.Max(_cell, (xp - xm) * _cell);
            return (values[lz * _cols + xp] - values[lz * _cols + xm]) / span;
        }

        private float GradientZ(float[] values, int lx, int lz)
        {
            var zm = Mathf.Max(0, lz - 1);
            var zp = Mathf.Min(_rows - 1, lz + 1);
            var span = Mathf.Max(_cell, (zp - zm) * _cell);
            return (values[zp * _cols + lx] - values[zm * _cols + lx]) / span;
        }

        private float[] BoxMean(float[] values, int radius)
        {
            var mean = new float[values.Length];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var sum = 0f;
                var hits = 0;
                for (var dz = -radius; dz <= radius; dz++)
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var nz = Mathf.Clamp(lz + dz, 0, _rows - 1);
                    var nx = Mathf.Clamp(lx + dx, 0, _cols - 1);
                    sum += values[nz * _cols + nx];
                    hits++;
                }

                mean[lz * _cols + lx] = sum / hits;
            }

            return mean;
        }

        private void LocalStreets(float[] field, List<List<Vector2>> majorsFrom, System.Random rng,
            out List<List<Vector2>> majors, out List<List<Vector2>> minors)
        {
            var street = new bool[_inside.Length];
            for (var i = 0; i < majorsFrom.Count; i++)
                Stamp(street, majorsFrom[i], 0);
            var houses = new List<int>();
            for (var i = 0; i < _zone.Length; i++)
                if (SpacingOf(_zone[i]) > 0f)
                    houses.Add(i);
            Shuffle(houses, rng);
            var seeds = SeedsAlong(majorsFrom, 45f);
            for (var i = 0; i < Mathf.Min(400, houses.Count); i++)
                seeds.Add(CellWorld(houses[i] % _cols, houses[i] / _cols));
            majors = LayFamily(field, 0f, seeds, street, SpacingOf);
            minors = LayFamily(field, Mathf.PI / 2f, SeedsAlong(majors, 45f), street, CrossOf);
        }

        private static void Shuffle(List<int> values, System.Random rng)
        {
            for (var i = values.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }

        private static float SpacingOf(CityZoneKind zone) => zone switch
        {
            CityZoneKind.Core => 60f,
            CityZoneKind.Commercial => 70f,
            CityZoneKind.Mixed => 70f,
            CityZoneKind.Civic => 70f,
            CityZoneKind.Dense => 80f,
            CityZoneKind.Low => 105f,
            CityZoneKind.Terraced => 45f,
            CityZoneKind.Industry => 150f,
            _ => 0f
        };

        private float CrossOf(CityZoneKind zone) =>
            zone == CityZoneKind.Terraced ? 160f : SpacingOf(zone) * 1.6f;

        private List<Vector2> SeedsAlong(List<List<Vector2>> lines, float every)
        {
            var seeds = new List<Vector2>();
            for (var l = 0; l < lines.Count; l++)
            {
                var accrued = 0f;
                for (var i = 1; i < lines[l].Count; i++)
                {
                    accrued += Vector2.Distance(lines[l][i - 1], lines[l][i]);
                    if (accrued < every)
                        continue;
                    seeds.Add(lines[l][i]);
                    accrued = 0f;
                }
            }

            return seeds;
        }

        private List<List<Vector2>> LayFamily(float[] field, float turn, List<Vector2> seeds, bool[] street,
            Func<CityZoneKind, float> spacingOf)
        {
            var streets = new List<List<Vector2>>();
            var taken = new bool[_inside.Length];
            for (var s = 0; s < seeds.Count; s++)
            {
                var cell = LocalCell(seeds[s]);
                if (taken[cell] || !CanStreet(cell))
                    continue;
                var spacing = Mathf.Max(2, (int)(spacingOf(_zone[cell]) / _cell / 2f));
                var line = Trace(field, seeds[s], turn, -1, taken, spacing, street);
                line.Reverse();
                var forward = Trace(field, seeds[s], turn, 1, taken, spacing, street);
                line.AddRange(forward.GetRange(1, forward.Count - 1));
                if (line.Count * _cell < MinStreetMeters)
                    continue;
                Stamp(taken, line, spacing);
                Stamp(street, line, 0);
                streets.Add(Smooth(line, 1));
                if (SmoothWetTrace != null)
                    TraceSmoothWet(line, streets[^1], "trace");
            }

            return streets;
        }

        private List<Vector2> Trace(float[] field, Vector2 start, float turn, int sign, bool[] taken,
            int separation, bool[] street)
        {
            var points = new List<Vector2> { start };
            var x = start.x;
            var z = start.y;
            var hasPrev = false;
            var prev = Vector2.zero;
            var near = -1;
            var turned = 0f;
            for (var step = 0; step < 500; step++)
            {
                var cell = LocalCell(new Vector2(x, z));
                if (!NextDirection(field[cell] + turn, sign, hasPrev, prev, ref turned, out var direction))
                    break;
                x += direction.x * _cell;
                z += direction.y * _cell;
                var next = LocalCell(new Vector2(x, z));
                if (!CanStreet(next))
                    break;
                points.Add(new Vector2(x, z));
                prev = direction;
                hasPrev = true;
                if (street != null && step > 2 && street[next])
                    return points;
                if (step > 2 && taken[next] && near < 0)
                    near = points.Count - 1;
                if (near >= 0 && points.Count - near > separation + 1)
                    break;
            }

            return near < 0 ? points : points.GetRange(0, near);
        }

        private static bool NextDirection(float angle, int sign, bool hasPrev, Vector2 prev,
            ref float turned, out Vector2 direction)
        {
            direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            if (!hasPrev)
            {
                direction *= sign;
                return true;
            }

            if (Vector2.Dot(direction, prev) < 0f)
                direction = -direction;
            if (Vector2.Dot(direction, prev) < 0.3f)
                return false;
            turned += Mathf.Atan2(prev.x * direction.y - prev.y * direction.x,
                prev.x * direction.x + prev.y * direction.y);
            return Mathf.Abs(turned) <= 1.5f * Mathf.PI;
        }

        private void Stamp(bool[] mask, List<Vector2> points, int radius)
        {
            for (var p = 0; p < points.Count; p++)
            {
                var cell = LocalCell(points[p]);
                var lz = cell / _cols;
                var lx = cell - lz * _cols;
                for (var dz = -radius; dz <= radius; dz++)
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var nx = lx + dx;
                    var nz = lz + dz;
                    if (nx >= 0 && nz >= 0 && nx < _cols && nz < _rows)
                        mask[nz * _cols + nx] = true;
                }
            }
        }

        private bool CanStreet(int cell) => Array.IndexOf(NoStreet, _zone[cell]) < 0;

        private List<List<Vector2>> ConnectEnds(List<List<Vector2>> lines, bool[] street)
        {
            var result = new List<List<Vector2>>(lines.Count);
            for (var l = 0; l < lines.Count; l++)
            {
                var line = new List<Vector2>(lines[l]);
                for (var end = 0; end < 2; end++)
                {
                    if (line.Count < 3)
                        break;
                    var atEnd = end == 0;
                    var tip = atEnd ? line[0] : line[^1];
                    var back = atEnd ? line[2] : line[^3];
                    if (!NearestAhead(street, tip, back, 120f, out var target))
                        continue;
                    if (atEnd)
                        line.Insert(0, target);
                    else
                        line.Add(target);
                }

                result.Add(line);
            }

            return result;
        }

        private bool NearestAhead(bool[] street, Vector2 tip, Vector2 back, float reachMeters,
            out Vector2 target)
        {
            target = default;
            var dx = tip.x - back.x;
            var dz = tip.y - back.y;
            var length = Mathf.Max(Mathf.Sqrt(dx * dx + dz * dz), 1e-6f);
            var cell = LocalCell(tip);
            var lz = cell / _cols;
            var lx = cell - lz * _cols;
            var radius = (int)(reachMeters / _cell);
            var best = float.MaxValue;
            var found = false;
            for (var z = Mathf.Max(0, lz - radius); z <= Mathf.Min(_rows - 1, lz + radius); z++)
            for (var x = Mathf.Max(0, lx - radius); x <= Mathf.Min(_cols - 1, lx + radius); x++)
            {
                if (!street[z * _cols + x])
                    continue;
                var point = CellWorld(x, z);
                var vx = point.x - tip.x;
                var vz = point.y - tip.y;
                var d = Mathf.Sqrt(vx * vx + vz * vz);
                if (d > reachMeters || d < 1e-6f || (vx * dx + vz * dz) / (d * length) < 0.5f)
                    continue;
                if (d < 1.5f * _cell)
                    return false;
                if (d >= best)
                    continue;
                best = d;
                target = point;
                found = true;
            }

            if (!found)
                return false;
            for (var k = 1; k <= 3; k++)
                if (!OpenGround(Vector2.Lerp(tip, target, k / 4f)))
                    return false;
            return true;
        }

        private bool OpenGround(Vector2 point)
        {
            var cell = LocalCell(point);
            return !_water[cell] && _zone[cell] != CityZoneKind.Outside;
        }
    }
}
