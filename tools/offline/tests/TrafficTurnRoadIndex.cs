// Small uniform-grid nearest-road lookup for the turn report. The report needs, for a rounded pose, the
// distance to the nearest road of ANY kind (the source road alone misses the crossing road inside a
// junction). 335 polylines / ~2 segments each is small, but it is queried tens of thousands of times, so a
// 30 m grid keeps the report fast without changing any game code.

using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.OfflineTests
{
    internal readonly struct RoadContact
    {
        public RoadContact(float distance, float halfWidth, int roadIndex, RoadClass roadClass)
        {
            Distance = distance;
            HalfWidth = halfWidth;
            RoadIndex = roadIndex;
            RoadClass = roadClass;
        }

        public float Distance { get; }
        public float HalfWidth { get; }
        public int RoadIndex { get; }
        public RoadClass RoadClass { get; }
        public bool Found => RoadIndex >= 0;
    }

    internal sealed class RoadSegmentIndex
    {
        private const float CellSizeMeters = 30f;
        private const int SearchRadius = 2;

        private readonly float[] _ax;
        private readonly float[] _az;
        private readonly float[] _bx;
        private readonly float[] _bz;
        private readonly float[] _halfWidth;
        private readonly int[] _roadIndex;
        private readonly RoadClass[] _class;
        private readonly Dictionary<long, List<int>> _cells = new();

        public RoadSegmentIndex(IReadOnlyList<RoadPolyline> roads)
        {
            var count = 0;
            for (var i = 0; i < roads.Count; i++)
            {
                if (roads[i]?.pointsXZ == null) continue;
                count += Mathf.Max(0, roads[i].pointsXZ.Count - 1);
            }

            _ax = new float[count];
            _az = new float[count];
            _bx = new float[count];
            _bz = new float[count];
            _halfWidth = new float[count];
            _roadIndex = new int[count];
            _class = new RoadClass[count];

            var segment = 0;
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null) continue;
                for (var p = 0; p + 1 < road.pointsXZ.Count; p++)
                {
                    var a = road.pointsXZ[p];
                    var b = road.pointsXZ[p + 1];
                    _ax[segment] = a.x;
                    _az[segment] = a.y;
                    _bx[segment] = b.x;
                    _bz[segment] = b.y;
                    _halfWidth[segment] = Mathf.Max(0f, road.widthMeters) * 0.5f;
                    _roadIndex[segment] = i;
                    _class[segment] = road.roadClass;
                    AddToCells(segment);
                    segment++;
                }
            }
        }

        public RoadContact Nearest(Vector3 position)
        {
            var cellX = Mathf.FloorToInt(position.x / CellSizeMeters);
            var cellZ = Mathf.FloorToInt(position.z / CellSizeMeters);
            var nearest = float.MaxValue;
            var nearestSegment = -1;
            for (var radius = 0; radius <= SearchRadius; radius++)
                ScanRing(cellX, cellZ, radius, position, ref nearest, ref nearestSegment);

            if (nearestSegment < 0)
            {
                for (var i = 0; i < _ax.Length; i++)
                    ScanSegment(i, position, ref nearest, ref nearestSegment);
            }

            return nearestSegment < 0
                ? new RoadContact(float.MaxValue, 0f, -1, RoadClass.Local)
                : new RoadContact(nearest, _halfWidth[nearestSegment], _roadIndex[nearestSegment],
                    _class[nearestSegment]);
        }

        private void ScanRing(int cellX, int cellZ, int radius, Vector3 position, ref float nearest,
            ref int nearestSegment)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                for (var dz = -radius; dz <= radius; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius) continue;
                    if (!_cells.TryGetValue(Key(cellX + dx, cellZ + dz), out var segments)) continue;
                    for (var i = 0; i < segments.Count; i++)
                        ScanSegment(segments[i], position, ref nearest, ref nearestSegment);
                }
            }
        }

        private void ScanSegment(int segment, Vector3 position, ref float nearest, ref int nearestSegment)
        {
            var distance = DistanceToSegment(position, _ax[segment], _az[segment], _bx[segment], _bz[segment]);
            if (distance >= nearest) return;
            nearest = distance;
            nearestSegment = segment;
        }

        private void AddToCells(int segment)
        {
            var minX = Mathf.FloorToInt(Mathf.Min(_ax[segment], _bx[segment]) / CellSizeMeters);
            var maxX = Mathf.FloorToInt(Mathf.Max(_ax[segment], _bx[segment]) / CellSizeMeters);
            var minZ = Mathf.FloorToInt(Mathf.Min(_az[segment], _bz[segment]) / CellSizeMeters);
            var maxZ = Mathf.FloorToInt(Mathf.Max(_az[segment], _bz[segment]) / CellSizeMeters);
            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    var key = Key(x, z);
                    if (!_cells.TryGetValue(key, out var list))
                    {
                        list = new List<int>(4);
                        _cells[key] = list;
                    }

                    list.Add(segment);
                }
            }
        }

        private static long Key(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        private static float DistanceToSegment(Vector3 point, float ax, float az, float bx, float bz)
        {
            var abX = bx - ax;
            var abZ = bz - az;
            var apX = point.x - ax;
            var apZ = point.z - az;
            var lengthSq = abX * abX + abZ * abZ;
            var t = lengthSq > 0.000001f ? Mathf.Clamp01((apX * abX + apZ * abZ) / lengthSq) : 0f;
            var dx = point.x - (ax + abX * t);
            var dz = point.z - (az + abZ * t);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
