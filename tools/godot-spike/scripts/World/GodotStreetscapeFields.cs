// GodotStreetscapeFields.cs — lookups the streetscape dresser filters placements with: a 2 m raster of the distance
// to the nearest road edge (0 on the carriageway) and a 32 m grid of building footprints (rotated rect tests).

using System;
using System.Collections.Generic;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotStreetscapeFields
    {
        private const float RoadCellM = 2f;
        private const float RoadUnitM = 0.02f; // byte units -> 5.1 m range, the largest pad any rule needs
        public const float RoadFarM = 255 * RoadUnitM;
        private const float BuildingCellM = 32f;

        private readonly byte[] _road;
        private readonly int _rw, _rh;
        private readonly SceneBuildingRec[] _b;
        private readonly Dictionary<long, List<int>> _grid = new();

        public GodotStreetscapeFields(LoadedWorldSimScene scene, SceneBuildingRec[] buildings, float worldX, float worldZ)
        {
            _rw = (int)MathF.Ceiling(worldX / RoadCellM) + 1;
            _rh = (int)MathF.Ceiling(worldZ / RoadCellM) + 1;
            _road = new byte[_rw * _rh];
            Array.Fill(_road, (byte)255);
            if (scene?.Polylines != null)
                foreach (var road in scene.Polylines) RasterRoad(road);
            _b = buildings ?? Array.Empty<SceneBuildingRec>();
            for (var i = 0; i < _b.Length; i++) AddBuilding(i);
        }

        // Metres from (x, z) to the nearest road edge; 0 on a road, RoadFarM when farther than the raster tracks.
        public float RoadEdgeDist(float x, float z)
        {
            var gx = (int)(x / RoadCellM + 0.5f);
            var gz = (int)(z / RoadCellM + 0.5f);
            if (gx < 0 || gz < 0 || gx >= _rw || gz >= _rh) return RoadFarM;
            return _road[gz * _rw + gx] * RoadUnitM;
        }

        // Road-normal direction at (x, z), pointing away from the road (central difference of the distance raster).
        public (float nx, float nz) AwayFromRoad(float x, float z)
        {
            var dx = RoadEdgeDist(x + RoadCellM, z) - RoadEdgeDist(x - RoadCellM, z);
            var dz = RoadEdgeDist(x, z + RoadCellM) - RoadEdgeDist(x, z - RoadCellM);
            var len = MathF.Sqrt(dx * dx + dz * dz);
            return len < 1e-4f ? (0f, 0f) : (dx / len, dz / len);
        }

        public bool InsideBuilding(float x, float z, float clearance)
        {
            if (!_grid.TryGetValue(Key(x, z), out var list)) return false;
            foreach (var i in list)
                if (InRect(in _b[i], x, z, clearance)) return true;
            return false;
        }

        // Height of the nearest building under maxH within radius (cells cover radius <= BuildingCellM), or -1.
        public float NearestLowBuildingH(float x, float z, float radius, float maxH)
        {
            var best = radius * radius;
            var h = -1f;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!_grid.TryGetValue(Key(x + ox * BuildingCellM, z + oz * BuildingCellM), out var list)) continue;
                foreach (var i in list)
                {
                    if (_b[i].H >= maxH) continue;
                    float dx = _b[i].Cx - x, dz = _b[i].Cz - z;
                    var d = dx * dx + dz * dz;
                    if (d >= best) continue;
                    best = d;
                    h = _b[i].H;
                }
            }
            return h;
        }

        private static bool InRect(in SceneBuildingRec b, float x, float z, float clearance)
        {
            float dx = x - b.Cx, dz = z - b.Cz;
            float c = MathF.Cos(b.YawRad), s = MathF.Sin(b.YawRad);
            var lx = dx * c - dz * s;
            var lz = dx * s + dz * c;
            return MathF.Abs(lx) <= b.W * 0.5f + clearance && MathF.Abs(lz) <= b.D * 0.5f + clearance;
        }

        private static long Key(float x, float z) =>
            ((long)(int)MathF.Floor(x / BuildingCellM) << 32) | (uint)(int)MathF.Floor(z / BuildingCellM);

        // A building goes into every cell its bounding circle (plus a clearance margin) touches.
        private void AddBuilding(int i)
        {
            ref readonly var b = ref _b[i];
            var r = 0.5f * MathF.Sqrt(b.W * b.W + b.D * b.D) + 1.5f;
            for (var x = MathF.Floor((b.Cx - r) / BuildingCellM); x <= MathF.Floor((b.Cx + r) / BuildingCellM); x++)
            for (var z = MathF.Floor((b.Cz - r) / BuildingCellM); z <= MathF.Floor((b.Cz + r) / BuildingCellM); z++)
            {
                var key = ((long)(int)x << 32) | (uint)(int)z;
                if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>(4);
                list.Add(i);
            }
        }

        private void RasterRoad(RoadPolyline road)
        {
            var pts = road?.pointsXZ;
            if (pts == null || pts.Count < 2) return;
            var half = MathF.Max(1f, road.widthMeters * 0.5f);
            for (var k = 1; k < pts.Count; k++)
                RasterSegment(pts[k - 1].x, pts[k - 1].y, pts[k].x, pts[k].y, half);
        }

        private void RasterSegment(float ax, float az, float bx, float bz, float half)
        {
            var pad = half + RoadFarM;
            var x0 = Math.Max(0, (int)((MathF.Min(ax, bx) - pad) / RoadCellM));
            var x1 = Math.Min(_rw - 1, (int)((MathF.Max(ax, bx) + pad) / RoadCellM) + 1);
            var z0 = Math.Max(0, (int)((MathF.Min(az, bz) - pad) / RoadCellM));
            var z1 = Math.Min(_rh - 1, (int)((MathF.Max(az, bz) + pad) / RoadCellM) + 1);
            float ex = bx - ax, ez = bz - az;
            var len2 = MathF.Max(1e-6f, ex * ex + ez * ez);
            for (var gz = z0; gz <= z1; gz++)
            for (var gx = x0; gx <= x1; gx++)
            {
                float px = gx * RoadCellM - ax, pz = gz * RoadCellM - az;
                var t = Math.Clamp((px * ex + pz * ez) / len2, 0f, 1f);
                float qx = px - ex * t, qz = pz - ez * t;
                var edge = MathF.Max(0f, MathF.Sqrt(qx * qx + qz * qz) - half);
                var v = (byte)Math.Min(255f, edge / RoadUnitM);
                var idx = gz * _rw + gx;
                if (v < _road[idx]) _road[idx] = v;
            }
        }
    }
}
