// GodotMountedDrivingController.Collision.cs — Zero-GC spatial-hashed building OBB & fence segment
// collision solver for vehicles and horses: prevents wall-clipping, building-interior penetration,
// fence pass-through, and unsafe driver exits while smoothly sliding & deflecting along barriers.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMountedDrivingController
    {
        private readonly struct BldgObb
        {
            public readonly int BuildingIndex;
            public readonly float X, Z, HalfW, HalfD, CosY, SinY, BoundR;
            public BldgObb(int buildingIndex, float x, float z, float hw, float hd, float cosY, float sinY)
            { BuildingIndex = buildingIndex; X = x; Z = z; HalfW = hw; HalfD = hd; CosY = cosY; SinY = sinY; BoundR = MathF.Sqrt(hw * hw + hd * hd); }
        }

        private readonly struct FenceSeg
        {
            public readonly float Ax, Az, Bx, Bz, HalfThick;
            public FenceSeg(float ax, float az, float bx, float bz, float ht)
            { Ax = ax; Az = az; Bx = bx; Bz = bz; HalfThick = ht; }
        }

        private const float ColCellM = 32f;
        private const float CarBldgPadM = 1.85f, CarFencePadM = 1.25f;
        private const float HorseBldgPadM = 0.75f, HorseFencePadM = 0.55f;

        private readonly List<BldgObb> _bldgObbs = new(1024);
        private readonly Dictionary<long, List<int>> _bldgGrid = new(512);
        private readonly List<FenceSeg> _fenceSegs = new(2048);
        private readonly Dictionary<long, List<int>> _fenceGrid = new(512);
        private readonly List<int> _hitIdxBuf = new(32);
        private readonly HashSet<int> _seenIdxBuf = new(32);
        private List<WorldSimBuildingMeta> _indexedBuildingsRef;
        private bool _fenceLoadAttempted;
        private StreetFenceLayout _renderedFences;
        private float _impactAudioCooldown;
        private Vector2 _obstacleFace;
        private bool _hasObstacleFace;
        private float _contactRelease;
        private BumperContact _bumperContact;

        public readonly record struct BumperContact(Vector3 Position, Vector3 Normal, float NormalSpeed);

        public bool TryTakeBumperContact(out BumperContact contact)
        {
            contact = _bumperContact;
            _bumperContact = default;
            return contact.NormalSpeed > 0f;
        }

        public void EnsureCollisionContext(string sceneJsonPath, List<WorldSimBuildingMeta> buildings)
        {
            var layout = StreetFenceLayout.For(buildings);
            if (!ReferenceEquals(layout,_renderedFences))
            {
                _renderedFences = layout;
                _fenceSegs.Clear(); _fenceGrid.Clear();
                _fenceLoadAttempted = layout != null;
                if (layout != null)
                    foreach (var s in layout.Spans) AddDriveFence(s.A.X,s.A.Y,s.B.X,s.B.Y,s.HalfWidth);
            }
            if (layout == null) EnsureFenceSegmentsLoaded(sceneJsonPath);
            EnsureBuildingIndex(buildings);
        }

        public void EnsureFenceSegmentsLoaded(string sceneJsonPath)
        {
            if (_fenceLoadAttempted || string.IsNullOrWhiteSpace(sceneJsonPath)) return;
            _fenceLoadAttempted = true;
            var fencePath = Path.Combine(Path.GetDirectoryName(sceneJsonPath) ?? "", "placements", "placements-fences.json");
            if (!File.Exists(fencePath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(fencePath));
                if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return;
                foreach (var line in lines.EnumerateArray())
                    AddFencePolyline(line);
            }
            catch { /* non-fatal optional fence placements */ }
        }

        private void AddFencePolyline(JsonElement line)
        {
            if (!line.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) return;
            bool hasPrev = false;
            float px = 0f, pz = 0f;
            foreach (var pt in pts.EnumerateArray())
            {
                if (pt.GetArrayLength() < 3) continue;
                float x = pt[0].GetSingle(), z = pt[2].GetSingle();
                if (hasPrev && (x - px) * (x - px) + (z - pz) * (z - pz) > 0.01f)
                {
                    AddDriveFence(px,pz,x,z,0.10f);
                }
                px = x; pz = z; hasPrev = true;
            }
        }

        private void AddDriveFence(float ax,float az,float bx,float bz,float width)
        {
            int index=_fenceSegs.Count;
            _fenceSegs.Add(new FenceSeg(ax,az,bx,bz,width));
            AddGridItem(_fenceGrid,index,MathF.Min(ax,bx),MathF.Min(az,bz),MathF.Max(ax,bx),MathF.Max(az,bz));
        }

        private void EnsureBuildingIndex(List<WorldSimBuildingMeta> buildings)
        {
            if (buildings == null || ReferenceEquals(buildings, _indexedBuildingsRef)) return;
            _indexedBuildingsRef = buildings;
            _bldgObbs.Clear();
            _bldgGrid.Clear();
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                if (b.Width < 1.2f || b.Depth < 1.2f) continue;
                var hw = MathF.Max(2.25f, b.Width * 0.5f);
                var hd = MathF.Max(2.25f, b.Depth * 0.5f);
                var obb = new BldgObb(i, b.X, b.Z, hw, hd, MathF.Cos(b.YawRad), MathF.Sin(b.YawRad));
                var idx = _bldgObbs.Count;
                _bldgObbs.Add(obb);
                var padR = obb.BoundR + CarBldgPadM + 4f;
                AddGridItem(_bldgGrid, idx, b.X - padR, b.Z - padR, b.X + padR, b.Z + padR);
            }
        }

        private void MoveWithObstacleCollision(float fwdX, float fwdZ, float throttle, float dt, GodotAudioBridge audio)
        {
            _hasObstacleFace = false;
            _contactRelease = MathF.Max(0f, _contactRelease - dt);
            var dx = fwdX * _speedMps * dt;
            var dz = fwdZ * _speedMps * dt;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            var steps = Math.Clamp((int)MathF.Ceiling(dist / 0.45f), 1, 6);
            var bldgPad = _isHorse ? HorseBldgPadM : CarBldgPadM;
            var fencePad = _isHorse ? HorseFencePadM : CarFencePadM;
            float hitNx = 0f, hitNz = 0f;
            bool anyHit = false, nearBldg = false;

            for (var s = 0; s < steps; s++)
            {
                float prevX = _posX, prevZ = _posZ;
                _posX += dx / steps;
                _posZ += dz / steps;
                if (ResolveObstaclesAt(ref _posX, ref _posZ, prevX, prevZ, bldgPad, fencePad, out var snx, out var snz, out var snb))
                { hitNx += snx; hitNz += snz; anyHit = true; }
                if (snb) nearBldg = true;
            }
            IsNearBuildingOrColliding = anyHit || nearBldg;
            if (anyHit)
            {
                ApplyCollisionDeflection(hitNx, hitNz, fwdX, fwdZ, throttle, dt, audio);
                _contactRelease = 0.25f;
            }
        }

        private void ApplyCollisionDeflection(float hitNx, float hitNz, float fwdX, float fwdZ, float throttle, float dt, GodotAudioBridge audio)
        {
            var nLen = MathF.Sqrt(hitNx * hitNx + hitNz * hitNz);
            if (nLen < 1e-4f) return;
            float nx = hitNx / nLen, nz = hitNz / nLen;
            var into = fwdX * nx + fwdZ * nz;
            if (_speedMps * into >= 0f) return;
            float normalSpeed = -_speedMps * into;
            if (!_isHorse && _hasObstacleFace && _contactRelease <= 0f && normalSpeed >= 3.8f)
                _bumperContact = new BumperContact(new Vector3(_obstacleFace.X, _posY + 0.52f, _obstacleFace.Y),
                    new Vector3(nx, 0f, nz), normalSpeed);

            float tx = -nz, tz = nx;
            if (fwdX * tx + fwdZ * tz < 0f) { tx = -tx; tz = -tz; }
            var yawErr = WrapAngle(MathF.Atan2(tx, tz) - _yawRad);
            _yawRad += Math.Clamp(yawErr, -2.8f * dt, 2.8f * dt);

            var vTan = (fwdX * tx + fwdZ * tz) * _speedMps;
            if (MathF.Abs(into) > 0.72f)
                _speedMps = MathF.Abs(throttle) > 0.05f ? Math.Clamp(_speedMps * 0.58f, -3.5f, 6.2f) : 0f;
            else
                _speedMps = Math.Clamp(vTan * 0.88f, -4.5f, 8.5f);

            if (audio != null && _impactAudioCooldown <= 0f && MathF.Abs(_speedMps) > 2.2f)
            { audio.PlayCue("hit_light"); _impactAudioCooldown = 0.65f; }
        }

        private bool ResolveObstaclesAt(
            ref float x, ref float z, float prevX, float prevZ, float bldgPad, float fencePad,
            out float nx, out float nz, out bool nearBldg)
        {
            nx = 0f; nz = 0f; nearBldg = false;
            var hit = false;
            for (var iter = 0; iter < 2; iter++)
            {
                if (_bldgObbs.Count > 0) ResolveBuildingHits(ref x, ref z, prevX, prevZ, bldgPad, ref nx, ref nz, ref hit, ref nearBldg);
                if (_fenceSegs.Count > 0) ResolveFenceHits(ref x, ref z, prevX, prevZ, fencePad, ref nx, ref nz, ref hit);
            }
            return hit;
        }

        private void ResolveBuildingHits(ref float x, ref float z, float prevX, float prevZ, float pad, ref float nx, ref float nz, ref bool hit, ref bool nearBldg)
        {
            QueryGrid(_bldgGrid, x, z, pad + 6f);
            for (var i = 0; i < _hitIdxBuf.Count; i++)
            {
                var b = _bldgObbs[_hitIdxBuf[i]];
                float dx = x - b.X, dz = z - b.Z, maxR = b.BoundR + pad + 4f;
                if (dx * dx + dz * dz > maxR * maxR) continue;
                float lx = b.CosY * dx - b.SinY * dz, lz = b.SinY * dx + b.CosY * dz;
                float ex = b.HalfW + pad, ez = b.HalfD + pad;
                if (MathF.Abs(lx) < ex + 3.5f && MathF.Abs(lz) < ez + 3.5f) nearBldg = true;
                if (ResolveGarageAperture(b.BuildingIndex, ref x, ref z, prevX, prevZ, ref nx, ref nz, ref hit)) continue;
                if (MathF.Abs(lx) >= ex || MathF.Abs(lz) >= ez) continue;

                float penX = ex - MathF.Abs(lx), penZ = ez - MathF.Abs(lz), lnx = 0f, lnz = 0f;
                if (penX < penZ) { lnx = lx >= 0f ? 1f : -1f; lx = lnx * ex; }
                else { lnz = lz >= 0f ? 1f : -1f; lz = lnz * ez; }
                x = b.X + b.CosY * lx + b.SinY * lz;
                z = b.Z - b.SinY * lx + b.CosY * lz;
                nx += b.CosY * lnx + b.SinY * lnz;
                nz += -b.SinY * lnx + b.CosY * lnz;
                _obstacleFace = new Vector2(x - (b.CosY * lnx + b.SinY * lnz) * pad, z - (-b.SinY * lnx + b.CosY * lnz) * pad);
                _hasObstacleFace = true;
                hit = true;
            }
        }

        private void ResolveFenceHits(ref float x, ref float z, float prevX, float prevZ, float pad, ref float nx, ref float nz, ref bool hit)
        {
            QueryGrid(_fenceGrid, x, z, pad + 2f);
            for (var i = 0; i < _hitIdxBuf.Count; i++)
            {
                var s = _fenceSegs[_hitIdxBuf[i]];
                float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, lenSq = abx * abx + abz * abz;
                if (lenSq < 1e-6f) continue;
                var t = Math.Clamp(((x - s.Ax) * abx + (z - s.Az) * abz) / lenSq, 0f, 1f);
                float cx = s.Ax + abx * t, cz = s.Az + abz * t, dx = x - cx, dz = z - cz, d2 = dx * dx + dz * dz;
                var rad = pad + s.HalfThick;
                if (d2 >= rad * rad) continue;
                float px, pz;
                if (d2 > 1e-6f) { var d = MathF.Sqrt(d2); px = dx / d; pz = dz / d; x += px * (rad - d); z += pz * (rad - d); }
                else
                {
                    var inv = 1f / MathF.Sqrt(lenSq); px = -abz * inv; pz = abx * inv;
                    if ((prevX - cx) * px + (prevZ - cz) * pz < 0f) { px = -px; pz = -pz; }
                    x = cx + px * rad; z = cz + pz * rad;
                }
                nx += px; nz += pz; hit = true;
                _obstacleFace = new Vector2(cx + px * s.HalfThick, cz + pz * s.HalfThick);
                _hasObstacleFace = true;
            }
        }

        private Vector3 ResolveSafeExitPosition(float carX, float carY, float carZ, float yaw)
        {
            float rx = MathF.Cos(yaw), rz = -MathF.Sin(yaw), fx = MathF.Sin(yaw), fz = MathF.Cos(yaw);
            ReadOnlySpan<Vector2> offsets = stackalloc Vector2[]
            { new(-rx * 1.80f, -rz * 1.80f), new(rx * 1.80f, rz * 1.80f), new(-fx * 2.95f, -fz * 2.95f) };
            for (var i = 0; i < offsets.Length; i++)
            {
                float ex = carX + offsets[i].X, ez = carZ + offsets[i].Y;
                if (!ResolveObstaclesAt(ref ex, ref ez, carX, carZ, 0.55f, 0.45f, out _, out _, out _))
                    return new Vector3(ex, carY, ez);
            }
            float fbX = carX - rx * 1.80f, fbZ = carZ - rz * 1.80f;
            ResolveObstaclesAt(ref fbX, ref fbZ, carX, carZ, 0.55f, 0.45f, out _, out _, out _);
            return new Vector3(fbX, carY, fbZ);
        }

        private bool ResolveObstaclesForPoint(ref float x, ref float z, float prevX, float prevZ, float pad = 0.52f) =>
            ResolveObstaclesAt(ref x, ref z, prevX, prevZ, pad, pad * 0.85f, out _, out _, out _);

        private static void AddGridItem(Dictionary<long, List<int>> grid, int idx, float minX, float minZ, float maxX, float maxZ)
        {
            int x0 = (int)MathF.Floor(minX / ColCellM), x1 = (int)MathF.Floor(maxX / ColCellM);
            int z0 = (int)MathF.Floor(minZ / ColCellM), z1 = (int)MathF.Floor(maxZ / ColCellM);
            for (var gx = x0; gx <= x1; gx++)
                for (var gz = z0; gz <= z1; gz++)
                {
                    var key = ((long)gx << 32) | (uint)gz;
                    if (!grid.TryGetValue(key, out var list)) { list = new List<int>(8); grid[key] = list; }
                    list.Add(idx);
                }
        }

        private void QueryGrid(Dictionary<long, List<int>> grid, float x, float z, float radius)
        {
            _hitIdxBuf.Clear();
            _seenIdxBuf.Clear();
            int x0 = (int)MathF.Floor((x - radius) / ColCellM), x1 = (int)MathF.Floor((x + radius) / ColCellM);
            int z0 = (int)MathF.Floor((z - radius) / ColCellM), z1 = (int)MathF.Floor((z + radius) / ColCellM);
            for (var gx = x0; gx <= x1; gx++)
                for (var gz = z0; gz <= z1; gz++)
                    if (grid.TryGetValue(((long)gx << 32) | (uint)gz, out var bucket))
                        for (var i = 0; i < bucket.Count; i++)
                            if (_seenIdxBuf.Add(bucket[i])) _hitIdxBuf.Add(bucket[i]);
        }

        private static float WrapAngle(float rad)
        {
            while (rad > MathF.PI) rad -= MathF.PI * 2f;
            while (rad < -MathF.PI) rad += MathF.PI * 2f;
            return rad;
        }
    }
}
