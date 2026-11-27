using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>Zone kinds of the zoning prototype; Port is the real-city sea-coast addition.</summary>
    public enum CityZoneKind
    {
        Core,
        Mixed,
        Commercial,
        Industry,
        Port,
        Dense,
        Low,
        Terraced,
        Civic,
        Park,
        Reserve,
        Water,
        Outside
    }

    /// <summary>
    ///     Zoning prototype v2: plan core, rings, arterials, industry, green land and shore first,
    ///     then shape the ground to the steepest grade each planned zone allows.
    /// </summary>
    public sealed partial class CityZonePlan
    {
        private const float ReserveSlope = 0.35f;
        private const float OffGroundMeters = 12f;
        private const float MinPieceHectares = 2f;

        private LandformField _ground;
        private LandformField _shaped;
        private Rect _pad;
        private Vector2 _center;
        private Vector2 _highway;
        private float _cell;
        private float _seaLevel;
        private int _width;
        private int _height;
        private int _x0;
        private int _z0;
        private int _cols;
        private int _rows;
        private CitySiteType _siteType;
        private byte[] _waterMask;
        private CityZoneKind[] _zone;
        private CityZoneKind[] _planned;
        private bool[] _inside;
        private bool[] _water;
        private float[] _steep;
        private float _growToSea;
        private float _bayMeters;
        // Ground cells earlier towns already hold; this town plans nothing there.
        private bool[] _claimed;
        private readonly List<int> _claimedHoles = new();
        private int _insideBeforeGrow;

        public LandformField Shaped => _shaped;
        public float BuiltHectares { get; private set; }
        public float ReserveHectares { get; private set; }
        public float TerracedHectares { get; private set; }
        public float PortHectares { get; private set; }
        public float MeanChangeMeters { get; private set; }
        public float GrownHectares { get; private set; }
        /// <summary>Hectares the bay fill added to the inside mask.</summary>
        public float BayHectares { get; private set; }
        /// <summary>XZ bounds of the final inside mask (the grown land when the sea fill ran).</summary>
        public Rect InsideBounds { get; private set; }

        public static CityZonePlan Build(LandformField ground, Rect padBounds, Vector2 center, Vector2 highwayPoint,
            int layoutSeed, CitySiteType siteType, byte[] waterMask, float seaLevel,
            float growToSeaMeters = 0f, float bayMeters = 0f, bool[] claimed = null)
        {
            var plan = new CityZonePlan
            {
                _growToSea = Mathf.Max(0f, growToSeaMeters),
                _bayMeters = Mathf.Max(0f, bayMeters),
                _claimed = claimed
            };
            if (ground == null ||
                !plan.Prepare(ground, padBounds, center, highwayPoint, siteType, waterMask, seaLevel))
                return plan;
            plan.PlanZones(layoutSeed);
            plan.ApplyWaterAndShore();
            plan._planned = (CityZoneKind[])plan._zone.Clone();
            plan.ApplyReserveAndShape();
            plan.Measure();
            return plan;
        }

        /// <summary>Nearest plan cell; Outside off the field or off the planned pad.</summary>
        public bool IsReserve(Vector2 xz) => ZoneAt(xz) == CityZoneKind.Reserve;

        public CityZoneKind ZoneAt(Vector2 xz)
        {
            if (_zone == null || _ground == null)
                return CityZoneKind.Outside;
            var x = Mathf.RoundToInt((xz.x - _ground.OriginXZ.x) / _cell - 0.5f);
            var z = Mathf.RoundToInt((xz.y - _ground.OriginXZ.y) / _cell - 0.5f);
            if (x < _x0 || z < _z0 || x >= _x0 + _cols || z >= _z0 + _rows)
                return CityZoneKind.Outside;
            return _zone[Local(x, z)];
        }

        public bool IsInside(Vector2 xz)
        {
            if (_inside == null || _ground == null)
                return false;
            var x = Mathf.RoundToInt((xz.x - _ground.OriginXZ.x) / _cell - 0.5f);
            var z = Mathf.RoundToInt((xz.y - _ground.OriginXZ.y) / _cell - 0.5f);
            if (x < _x0 || z < _z0 || x >= _x0 + _cols || z >= _z0 + _rows)
                return false;
            return _inside[Local(x, z)];
        }

        private bool Prepare(LandformField ground, Rect padBounds, Vector2 center, Vector2 highwayPoint,
            CitySiteType siteType, byte[] waterMask, float seaLevel)
        {
            if (padBounds.width <= 0f || padBounds.height <= 0f)
                return false;
            _ground = ground;
            _pad = padBounds;
            _center = center;
            _highway = highwayPoint;
            _siteType = siteType;
            _waterMask = waterMask;
            _seaLevel = seaLevel;
            _cell = ground.CellSize;
            _width = ground.Width;
            _height = ground.Height;
            var origin = ground.OriginXZ;
            // The sea fill needs room to grow past the pad; without it the grid is the pad, as before.
            var margin = _growToSea > 0f ? Mathf.CeilToInt((_growToSea + _bayMeters) / _cell) + 10 : 0;
            _x0 = ClampColumn(Mathf.FloorToInt((padBounds.xMin - origin.x) / _cell) - margin);
            _z0 = ClampRow(Mathf.FloorToInt((padBounds.yMin - origin.y) / _cell) - margin);
            var x1 = ClampColumn(Mathf.CeilToInt((padBounds.xMax - origin.x) / _cell) - 1 + margin);
            var z1 = ClampRow(Mathf.CeilToInt((padBounds.yMax - origin.y) / _cell) - 1 + margin);
            if (x1 < _x0 || z1 < _z0)
                return false;
            _cols = x1 - _x0 + 1;
            _rows = z1 - _z0 + 1;
            var count = _cols * _rows;
            _zone = new CityZoneKind[count];
            _inside = new bool[count];
            _water = new bool[count];
            _steep = new float[count];
            for (var i = 0; i < count; i++)
                _zone[i] = CityZoneKind.Outside;
            FillWater();
            FillSteep();
            return true;
        }

        private void FillWater()
        {
            var masked = _waterMask != null && _waterMask.Length == _width * _height;
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var x = _x0 + lx;
                var z = _z0 + lz;
                var index = Local(x, z);
                _water[index] = masked
                    ? _waterMask[z * _width + x] != 0
                    : Height(x, z) <= _seaLevel;
            }
        }

        private void FillSteep()
        {
            // A 75 m window: the prototype read slope over five 15 m cells, so keep the window in metres.
            var count = _cols * _rows;
            var radius = Mathf.Max(1, Mathf.RoundToInt(37.5f / _cell));
            var slope = new float[count];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                slope[lz * _cols + lx] = SlopeAt(_x0 + lx, _z0 + lz);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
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
                    sum += slope[nz * _cols + nx];
                    hits++;
                }

                _steep[lz * _cols + lx] = hits > 0 ? sum / hits : slope[lz * _cols + lx];
            }
        }

        private void Measure()
        {
            var cellArea = _cell * _cell;
            int built = 0, reserve = 0, terraced = 0, port = 0;
            double change = 0;
            for (var i = 0; i < _zone.Length; i++)
            {
                var zone = _zone[i];
                if (!float.IsNaN(GradeOf(zone)))
                {
                    built++;
                    var world = WorldIndex(i);
                    change += Mathf.Abs(_shaped.WorldHeights[world] - _ground.WorldHeights[world]);
                }

                if (zone == CityZoneKind.Reserve)
                    reserve++;
                else if (zone == CityZoneKind.Terraced)
                    terraced++;
                else if (zone == CityZoneKind.Port)
                    port++;
            }

            BuiltHectares = built * cellArea / 10000f;
            ReserveHectares = reserve * cellArea / 10000f;
            TerracedHectares = terraced * cellArea / 10000f;
            PortHectares = port * cellArea / 10000f;
            MeanChangeMeters = built > 0 ? (float)(change / built) : 0f;
            GrownHectares = (CountInside() - _insideBeforeGrow) * cellArea / 10000f;
        }

        private static float GradeOf(CityZoneKind zone) => zone switch
        {
            CityZoneKind.Core => 0.05f,
            CityZoneKind.Mixed => 0.06f,
            CityZoneKind.Commercial => 0.06f,
            CityZoneKind.Industry => 0.04f,
            CityZoneKind.Port => 0.02f,
            CityZoneKind.Dense => 0.10f,
            CityZoneKind.Low => 0.15f,
            CityZoneKind.Terraced => 0.30f,
            CityZoneKind.Civic => 0.06f,
            _ => float.NaN
        };

        private static bool IsFixed(CityZoneKind zone) =>
            zone == CityZoneKind.Outside || zone == CityZoneKind.Water ||
            zone == CityZoneKind.Park || zone == CityZoneKind.Reserve;

        private int Local(int x, int z) => (z - _z0) * _cols + (x - _x0);

        private int WorldIndex(int i) => (_z0 + i / _cols) * _width + _x0 + i % _cols;

        private bool InPad(int x, int z)
        {
            var point = _ground.CellCenterXZ(x, z);
            return point.x >= _pad.xMin && point.x <= _pad.xMax &&
                   point.y >= _pad.yMin && point.y <= _pad.yMax;
        }

        private float Height(int x, int z) =>
            _ground.WorldHeights[Mathf.Clamp(z, 0, _height - 1) * _width + Mathf.Clamp(x, 0, _width - 1)];

        private float SlopeAt(int x, int z)
        {
            var xm = Mathf.Max(0, x - 1);
            var xp = Mathf.Min(_width - 1, x + 1);
            var zm = Mathf.Max(0, z - 1);
            var zp = Mathf.Min(_height - 1, z + 1);
            var gx = (Height(xp, z) - Height(xm, z)) / Mathf.Max(_cell, (xp - xm) * _cell);
            var gz = (Height(x, zp) - Height(x, zm)) / Mathf.Max(_cell, (zp - zm) * _cell);
            return Mathf.Sqrt(gx * gx + gz * gz);
        }

        private int ClampColumn(int value) => Mathf.Clamp(value, 0, _width - 1);

        private int ClampRow(int value) => Mathf.Clamp(value, 0, _height - 1);
    }
}
