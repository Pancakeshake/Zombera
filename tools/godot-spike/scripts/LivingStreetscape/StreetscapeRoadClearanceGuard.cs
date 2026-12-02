// StreetscapeRoadClearanceGuard.cs — Zero-GC XZ spatial hash guard enforcing strict road,
// driveway/service-lane, turnaround, building-footprint, and prop-overlap clearance for all
// G55 LivingStreetscape exterior props, signs, poles, traffic signal masts, and POI clusters.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class StreetscapeRoadClearanceGuard
    {
        private const float RoadCellSizeM = 32f;
        private const float BuildingCellSizeM = 48f;
        private const float PropCellSizeM = 24f;
        public const float RoadEdgeSafetyPadM = 0.65f;
        private const float BuildingClearPadM = 0.40f;

        private readonly struct RoadSeg
        {
            public readonly float Ax, Az, Bx, Bz, HalfClearW;
            public readonly bool IsServiceLane;
            public RoadSeg(float ax, float az, float bx, float bz, float halfClearW, bool isServiceLane)
            { Ax = ax; Az = az; Bx = bx; Bz = bz; HalfClearW = halfClearW; IsServiceLane = isServiceLane; }
        }

        private readonly struct TurnaroundDisc
        {
            public readonly float Cx, Cz, ClearR;
            public TurnaroundDisc(float cx, float cz, float clearR) { Cx = cx; Cz = cz; ClearR = clearR; }
        }

        private readonly struct BuildingObb
        {
            public readonly float Cx, Cz, Hw, Hd, Cos, Sin;
            public BuildingObb(float cx, float cz, float hw, float hd, float yaw)
            { Cx = cx; Cz = cz; Hw = hw; Hd = hd; Cos = MathF.Cos(yaw); Sin = MathF.Sin(yaw); }
        }

        private readonly struct PlacedFootprint
        {
            public readonly float Cx, Cz, RadiusM;
            public PlacedFootprint(float cx, float cz, float radiusM) { Cx = cx; Cz = cz; RadiusM = radiusM; }
        }

        private readonly List<RoadSeg> _segs = new(2048);
        private readonly Dictionary<long, List<int>> _roadGrid = new(1024);
        private readonly List<TurnaroundDisc> _turnarounds = new(64);
        private readonly List<BuildingObb> _buildings = new(512);
        private readonly Dictionary<long, List<int>> _bldgGrid = new(512);
        private readonly List<PlacedFootprint> _placed = new(512);
        private readonly Dictionary<long, List<int>> _placedGrid = new(256);

        private static readonly float[] NudgeDists = { 0f, 1.6f, 3.2f, 5.0f, 7.0f, 9.2f };
        private static readonly float[] NudgeAngles = { 0f, 0.55f, -0.55f, 1.20f, -1.20f, 2.15f, -2.15f, 3.1416f };

        public int IndexedRoadSegmentCount => _segs.Count;
        public int IndexedServiceLaneCount { get; private set; }
        public int IndexedBuildingCount => _buildings.Count;
        public int RegisteredPlacementCount => _placed.Count;

        public void Clear()
        {
            _segs.Clear();
            _roadGrid.Clear();
            _turnarounds.Clear();
            _buildings.Clear();
            _bldgGrid.Clear();
            _placed.Clear();
            _placedGrid.Clear();
            IndexedServiceLaneCount = 0;
        }

        public void Build(LoadedWorldSimScene scene, Vector2 focusCenter, float queryRadiusM = 1400f)
        {
            Clear();
            if (scene == null) return;
            IndexPolylines(scene, focusCenter, queryRadiusM);
            IndexBuildings(scene.Buildings, focusCenter, queryRadiusM);
        }

        public bool IsClearOfRoads(float x, float z, float propRadiusM)
        {
            var pad = MathF.Max(0.15f, propRadiusM);
            for (var i = 0; i < _turnarounds.Count; i++)
            {
                var t = _turnarounds[i];
                var r = t.ClearR + pad;
                var dx = x - t.Cx; var dz = z - t.Cz;
                if (dx * dx + dz * dz < r * r) return false;
            }

            if (_segs.Count == 0) return true;
            var cx = (int)MathF.Floor(x / RoadCellSizeM);
            var cz = (int)MathF.Floor(z / RoadCellSizeM);
            for (var oz = -1; oz <= 1; oz++)
                for (var ox = -1; ox <= 1; ox++)
                    if (HitsAnySegInCell(PackCell(cx + ox, cz + oz), x, z, pad)) return false;
            return true;
        }

        public bool IsClearOfBuildings(float x, float z, float propRadiusM)
        {
            if (_buildings.Count == 0) return true;
            var pad = MathF.Max(0.15f, propRadiusM) + BuildingClearPadM;
            var cx = (int)MathF.Floor(x / BuildingCellSizeM);
            var cz = (int)MathF.Floor(z / BuildingCellSizeM);
            for (var oz = -1; oz <= 1; oz++)
                for (var ox = -1; ox <= 1; ox++)
                    if (HitsAnyBuildingInCell(PackCell(cx + ox, cz + oz), x, z, pad)) return false;
            return true;
        }

        public bool IsClearOfPlaced(float x, float z, float propRadiusM)
        {
            if (_placed.Count == 0) return true;
            var cx = (int)MathF.Floor(x / PropCellSizeM);
            var cz = (int)MathF.Floor(z / PropCellSizeM);
            for (var oz = -1; oz <= 1; oz++)
                for (var ox = -1; ox <= 1; ox++)
                    if (HitsAnyPlacedInCell(PackCell(cx + ox, cz + oz), x, z, propRadiusM)) return false;
            return true;
        }

        public bool IsClearForPlacement(
            float x, float z, float propRadiusM, bool checkBuildings = true, bool checkPlaced = true) =>
            IsClearOfRoads(x, z, propRadiusM)
            && (!checkBuildings || IsClearOfBuildings(x, z, propRadiusM))
            && (!checkPlaced || IsClearOfPlaced(x, z, propRadiusM));

        public bool TryFindClearSpot(
            Vector2 preferredXZ, Vector2 pushDir, float propRadiusM, out Vector2 resolvedXZ,
            float maxNudgeM = 9.2f, bool checkBuildings = true, bool checkPlaced = true)
        {
            if (IsClearForPlacement(preferredXZ.X, preferredXZ.Y, propRadiusM, checkBuildings, checkPlaced))
            {
                resolvedXZ = preferredXZ;
                return true;
            }

            var baseAng = pushDir.LengthSquared() > 1e-4f ? MathF.Atan2(pushDir.Y, pushDir.X) : 0f;
            for (var dIdx = 1; dIdx < NudgeDists.Length; dIdx++)
            {
                var dist = NudgeDists[dIdx];
                if (dist > maxNudgeM + 0.01f) break;
                for (var aIdx = 0; aIdx < NudgeAngles.Length; aIdx++)
                {
                    var ang = baseAng + NudgeAngles[aIdx];
                    var cx = preferredXZ.X + MathF.Cos(ang) * dist;
                    var cz = preferredXZ.Y + MathF.Sin(ang) * dist;
                    if (!IsClearForPlacement(cx, cz, propRadiusM, checkBuildings, checkPlaced)) continue;
                    resolvedXZ = new Vector2(cx, cz);
                    return true;
                }
            }

            resolvedXZ = preferredXZ;
            return false;
        }

        public void RegisterPlaced(float x, float z, float propRadiusM)
        {
            var r = MathF.Max(0.15f, propRadiusM);
            var idx = _placed.Count;
            _placed.Add(new PlacedFootprint(x, z, r));
            var key = PackCell((int)MathF.Floor(x / PropCellSizeM), (int)MathF.Floor(z / PropCellSizeM));
            AddToGrid(_placedGrid, key, idx);
        }

        public int CountRoadClearanceViolations()
        {
            var violations = 0;
            for (var i = 0; i < _placed.Count; i++)
            {
                var p = _placed[i];
                if (!IsClearOfRoads(p.Cx, p.Cz, p.RadiusM)) violations++;
            }
            return violations;
        }

        public bool VerifyClearanceGuardSelfCheck()
        {
            if (_segs.Count > 0)
            {
                var s = _segs[0];
                var mx = (s.Ax + s.Bx) * 0.5f;
                var mz = (s.Az + s.Bz) * 0.5f;
                return !IsClearOfRoads(mx, mz, 0.45f);
            }

            var probe = new StreetscapeRoadClearanceGuard();
            probe.AddSegment(0f, 0f, 24f, 0f, 4.0f + RoadEdgeSafetyPadM, isServiceLane: false);
            return !probe.IsClearOfRoads(12f, 0f, 0.5f)
                && !probe.IsClearOfRoads(12f, 3.8f, 0.5f)
                && probe.IsClearOfRoads(12f, 6.2f, 0.5f);
        }

        private void IndexPolylines(LoadedWorldSimScene scene, Vector2 focusCenter, float queryRadiusM)
        {
            var raw = scene.QueryPolylinesNear(focusCenter.X, focusCenter.Y, queryRadiusM);
            if (raw == null || raw.Count == 0) raw = scene.Polylines;
            if (raw == null) return;

            for (var i = 0; i < raw.Count; i++)
            {
                var p = raw[i];
                if (p?.pointsXZ == null || p.pointsXZ.Count < 2) continue;
                var halfW = ResolveHalfRoadClearance(p);
                if (p.isServiceLane) IndexedServiceLaneCount++;
                for (var k = 0; k < p.pointsXZ.Count - 1; k++)
                {
                    var a = p.pointsXZ[k];
                    var b = p.pointsXZ[k + 1];
                    AddSegment(a.x, a.y, b.x, b.y, halfW, p.isServiceLane);
                }
                if (p.turnaroundRadiusMeters > 0.2f)
                {
                    var end = p.pointsXZ[p.pointsXZ.Count - 1];
                    _turnarounds.Add(new TurnaroundDisc(end.x, end.y, p.turnaroundRadiusMeters + RoadEdgeSafetyPadM));
                }
            }
        }

        private static float ResolveHalfRoadClearance(RoadPolyline p)
        {
            var baseHalf = p.widthMeters > 0.5f
                ? p.widthMeters * 0.5f
                : (p.isServiceLane ? 2.4f : 4.2f);
            var minHalf = p.isServiceLane ? 2.1f : 3.0f;
            return Math.Clamp(baseHalf, minHalf, 11.0f) + RoadEdgeSafetyPadM;
        }

        private void AddSegment(float ax, float az, float bx, float bz, float halfClearW, bool isServiceLane)
        {
            var idx = _segs.Count;
            _segs.Add(new RoadSeg(ax, az, bx, bz, halfClearW, isServiceLane));
            var pad = halfClearW + 2.0f;
            var minX = (int)MathF.Floor((MathF.Min(ax, bx) - pad) / RoadCellSizeM);
            var maxX = (int)MathF.Floor((MathF.Max(ax, bx) + pad) / RoadCellSizeM);
            var minZ = (int)MathF.Floor((MathF.Min(az, bz) - pad) / RoadCellSizeM);
            var maxZ = (int)MathF.Floor((MathF.Max(az, bz) + pad) / RoadCellSizeM);
            for (var gz = minZ; gz <= maxZ; gz++)
                for (var gx = minX; gx <= maxX; gx++)
                    AddToGrid(_roadGrid, PackCell(gx, gz), idx);
        }

        private void IndexBuildings(List<WorldSimBuildingMeta> buildings, Vector2 focusCenter, float queryRadiusM)
        {
            if (buildings == null || buildings.Count == 0) return;
            var maxR2 = (queryRadiusM + 120f) * (queryRadiusM + 120f);
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dx = b.X - focusCenter.X;
                var dz = b.Z - focusCenter.Y;
                if (dx * dx + dz * dz > maxR2) continue;

                var hw = MathF.Max(1.5f, b.Width * 0.5f);
                var hd = MathF.Max(1.5f, b.Depth * 0.5f);
                var idx = _buildings.Count;
                _buildings.Add(new BuildingObb(b.X, b.Z, hw, hd, b.YawRad));
                var r = MathF.Sqrt(hw * hw + hd * hd) + 2f;
                var minX = (int)MathF.Floor((b.X - r) / BuildingCellSizeM);
                var maxX = (int)MathF.Floor((b.X + r) / BuildingCellSizeM);
                var minZ = (int)MathF.Floor((b.Z - r) / BuildingCellSizeM);
                var maxZ = (int)MathF.Floor((b.Z + r) / BuildingCellSizeM);
                for (var gz = minZ; gz <= maxZ; gz++)
                    for (var gx = minX; gx <= maxX; gx++)
                        AddToGrid(_bldgGrid, PackCell(gx, gz), idx);
            }
        }

        private bool HitsAnySegInCell(long key, float x, float z, float pad)
        {
            if (!_roadGrid.TryGetValue(key, out var cell)) return false;
            for (var i = 0; i < cell.Count; i++)
            {
                var s = _segs[cell[i]];
                var minClear = s.HalfClearW + pad;
                if (DistSqPointToSegment(x, z, s.Ax, s.Az, s.Bx, s.Bz) < minClear * minClear) return true;
            }
            return false;
        }

        private bool HitsAnyBuildingInCell(long key, float x, float z, float pad)
        {
            if (!_bldgGrid.TryGetValue(key, out var cell)) return false;
            for (var i = 0; i < cell.Count; i++)
            {
                var b = _buildings[cell[i]];
                var dx = x - b.Cx;
                var dz = z - b.Cz;
                var lx = dx * b.Cos + dz * b.Sin;
                var lz = -dx * b.Sin + dz * b.Cos;
                if (MathF.Abs(lx) < b.Hw + pad && MathF.Abs(lz) < b.Hd + pad) return true;
            }
            return false;
        }

        private bool HitsAnyPlacedInCell(long key, float x, float z, float propRadiusM)
        {
            if (!_placedGrid.TryGetValue(key, out var cell)) return false;
            for (var i = 0; i < cell.Count; i++)
            {
                var p = _placed[cell[i]];
                var minD = p.RadiusM + propRadiusM;
                var dx = x - p.Cx;
                var dz = z - p.Cz;
                if (dx * dx + dz * dz < minD * minD) return true;
            }
            return false;
        }

        private static float DistSqPointToSegment(float px, float pz, float ax, float az, float bx, float bz)
        {
            var vx = bx - ax;
            var vz = bz - az;
            var lenSq = vx * vx + vz * vz;
            var t = lenSq > 1e-6f ? Math.Clamp(((px - ax) * vx + (pz - az) * vz) / lenSq, 0f, 1f) : 0f;
            var dx = px - (ax + vx * t);
            var dz = pz - (az + vz * t);
            return dx * dx + dz * dz;
        }

        private static void AddToGrid(Dictionary<long, List<int>> grid, long key, int value)
        {
            if (!grid.TryGetValue(key, out var list))
            {
                list = new List<int>(6);
                grid[key] = list;
            }
            list.Add(value);
        }

        private static long PackCell(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }
}
