// GodotPlaytestController.CollisionAndJump.cs — Spatial-hashed fence & tight building wall collision
// (Issues #04/#05 consuming EnterableBuildings.CollectNearbyWallSegments + unified +YawRad fallback),
// Space Jump / Smart Fence Vault with real animation (Issue #10/#11), and exact aimed shot ray/hitscan (Issue #11 R2).

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using System.Text.Json;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public readonly struct WorldCollisionSegment
    {
        public readonly float Ax, Az, Bx, Bz, HeightM, HalfThicknessM;
        public readonly bool IsFence;
        public WorldCollisionSegment(float ax, float az, float bx, float bz, float heightM, bool isFence, float halfThick = 0.06f)
        { Ax = ax; Az = az; Bx = bx; Bz = bz; HeightM = heightM; IsFence = isFence; HalfThicknessM = halfThick; }
    }

    public sealed partial class GodotPlaytestController
    {
        public delegate void ExternalWallCollector(Vector2 posXZ, float radiusM, List<WorldCollisionSegment> dest);
        public ExternalWallCollector ExternalWallSegmentsProvider { get; set; }

        private const float ColGridCellM = 24f;
        private const float PlayerColRadiusM = 0.42f;
        private const float WallMinHalfThickM = 0.25f;
        private const float DoorwayCutoutWidthM = 1.35f;
        private const float JumpInitialVelMps = 5.4f;
        private const float JumpGravityMps2 = -16.0f;
        private const float VaultDetectRangeM = 1.55f;
        private const float VaultDurationSec = 0.48f;
        private const float VaultPeakHeightM = 1.35f;
        private const float VaultClearDistM = 1.75f;

        private static readonly string[] VaultAnimClips = { "Vault", "Climb", "Jump_Start", "Jump", "Roll", "Sprint" };
        private static readonly string[] JumpAnimClips = { "Jump_Start", "Jump", "Vault", "Roll", "Sprint" };

        private readonly List<WorldCollisionSegment> _colSegs = new(4096);
        private readonly Dictionary<long, List<int>> _colGrid = new(512);
        private readonly List<int> _colQueryScratch = new(64);
        private readonly HashSet<int> _colSeenScratch = new(64);
        private readonly List<WorldCollisionSegment> _dynamicWallScratch = new(48);
        private readonly List<WallCollisionSegment> _enterableWallBuf = new(96);

        private int _staticFenceSegmentCount;
        private bool _colInitialized, _isVaulting, _hasEnterableWallsNear;
        private int _vaultIgnoredSegIdx = -1;
        private float _playerJumpOffsetY, _playerVertVel, _vaultElapsed;
        private Vector2 _vaultStartXZ, _vaultEndXZ;

        private bool _hasLiveShotResult, _liveShotHitEnemy;
        private int _liveShotHitEnemyId = -1;
        private long _lastAlignedFxId, _lastZombieFixTick = -1;
        private float _collisionAnimClock;
        private Vector3 _liveShotMuzzlePos, _liveShotImpactPos, _liveShotHitEnemyHeadPos;

        public int CollisionSegmentCount => _colSegs.Count;
        public int FenceCollisionSegmentCount => _staticFenceSegmentCount;
        public bool IsPlayerVaulting => _isVaulting;
        public float PlayerJumpOffsetY => _playerJumpOffsetY;

        private void InitializeWorldCollision()
        {
            if (_colInitialized) return;
            _colInitialized = true;
            _colSegs.Clear(); _colGrid.Clear(); _staticFenceSegmentCount = 0;
            LoadFenceSegmentsFromPlacements();
            BuildBuildingWallSegments();
            GodotCompanionVisuals.FenceClearanceSolver = ResolveK9FenceClearance;
        }

        private float SampleCameraGroundY(float x, float z) =>
            SampleWalkableGroundY(x, z) + (_camera?.ControlMode == GodotCameraControlMode.FirstPerson ? _playerJumpOffsetY : 0f);

        private float ComputeVaultBodyPitchRad() =>
            _isVaulting ? Mathf.DegToRad(26f * MathF.Sin(Math.Clamp(_vaultElapsed / VaultDurationSec, 0f, 1f) * MathF.PI)) : 0f;

        private void LoadFenceSegmentsFromPlacements()
        {
            var scenePath = _main?.AssetPaths?.SceneJsonPath;
            if (string.IsNullOrWhiteSpace(scenePath)) return;
            var fencePath = Path.Combine(Path.GetDirectoryName(scenePath) ?? "", "placements", "placements-fences.json");
            if (!File.Exists(fencePath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(fencePath));
                if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return;
                foreach (var line in lines.EnumerateArray())
                {
                    if (!line.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                    var prefab = line.TryGetProperty("prefab", out var pf) && pf.ValueKind == JsonValueKind.String ? pf.GetString() : "";
                    var h = ResolveFenceHeight(prefab); bool hasPrev = false; float px = 0f, pz = 0f;
                    foreach (var pt in pts.EnumerateArray())
                    {
                        if (pt.GetArrayLength() < 3) continue;
                        float x = pt[0].GetSingle(), z = pt[2].GetSingle();
                        if (hasPrev && (x - px) * (x - px) + (z - pz) * (z - pz) > 0.01f) { AddStaticSegment(new WorldCollisionSegment(px, pz, x, z, h, true, 0.08f)); _staticFenceSegmentCount++; }
                        px = x; pz = z; hasPrev = true;
                    }
                }
            }
            catch (Exception ex) { GD.PrintErr($"[COLLISION] fence load skipped: {ex.Message}"); }
        }

        private static float ResolveFenceHeight(string prefab) =>
            string.IsNullOrEmpty(prefab) ? 1.22f
            : (prefab.Contains("chain", StringComparison.OrdinalIgnoreCase) || prefab.Contains("metal", StringComparison.OrdinalIgnoreCase) || prefab.Contains("privacy", StringComparison.OrdinalIgnoreCase) ? 1.55f
                : (prefab.Contains("low", StringComparison.OrdinalIgnoreCase) || prefab.Contains("rail", StringComparison.OrdinalIgnoreCase) ? 0.95f : 1.22f));

        // Unified +YawRad transform matching GodotEnterableBuildingModels & 3D kit buildings (commit 25afa12d7).
        private void BuildBuildingWallSegments()
        {
            var buildings = _scene?.Buildings; if (buildings == null) return;
            var doorHalf = DoorwayCutoutWidthM * 0.5f;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i]; if (b.Width < 1.2f || b.Depth < 1.2f) continue;
                float hw = Math.Clamp(b.Width, 4.5f, 24f) * 0.5f, hd = Math.Clamp(b.Depth, 4.5f, 24f) * 0.5f;
                float wallH = MathF.Max(3.2f, b.Height), cosY = MathF.Cos(b.YawRad), sinY = MathF.Sin(b.YawRad);
                AddLocalWall(b.X, b.Z, cosY, sinY, -hw, -hd, -hw, hd, wallH);
                AddLocalWall(b.X, b.Z, cosY, sinY, hw, -hd, hw, hd, wallH);
                AddWallWithDoorCutout(b.X, b.Z, cosY, sinY, -hw, hw, -hd, doorHalf, wallH);
                if (b.Depth >= 7.5f) AddWallWithDoorCutout(b.X, b.Z, cosY, sinY, -hw, hw, hd, doorHalf, wallH);
                else AddLocalWall(b.X, b.Z, cosY, sinY, -hw, hd, hw, hd, wallH);
            }
        }

        private void AddWallWithDoorCutout(float ox, float oz, float cosY, float sinY, float minX, float maxX, float z, float doorHalf, float wallH)
        {
            if (maxX - minX <= doorHalf * 2.2f) return;
            AddLocalWall(ox, oz, cosY, sinY, minX, z, -doorHalf, z, wallH);
            AddLocalWall(ox, oz, cosY, sinY, doorHalf, z, maxX, z, wallH);
        }

        private void AddLocalWall(float ox, float oz, float cosY, float sinY, float ax, float az, float bx, float bz, float wallH) =>
            AddStaticSegment(new WorldCollisionSegment(ox + cosY * ax + sinY * az, oz - sinY * ax + cosY * az, ox + cosY * bx + sinY * bz, oz - sinY * bx + cosY * bz, wallH, false, WallMinHalfThickM));

        private void AddStaticSegment(WorldCollisionSegment seg)
        {
            var idx = _colSegs.Count; _colSegs.Add(seg);
            int minGx = (int)MathF.Floor(MathF.Min(seg.Ax, seg.Bx) / ColGridCellM), maxGx = (int)MathF.Floor(MathF.Max(seg.Ax, seg.Bx) / ColGridCellM);
            int minGz = (int)MathF.Floor(MathF.Min(seg.Az, seg.Bz) / ColGridCellM), maxGz = (int)MathF.Floor(MathF.Max(seg.Az, seg.Bz) / ColGridCellM);
            for (var gx = minGx; gx <= maxGx; gx++)
                for (var gz = minGz; gz <= maxGz; gz++)
                {
                    var key = ((long)gx << 32) | (uint)gz;
                    if (!_colGrid.TryGetValue(key, out var list)) { list = new List<int>(8); _colGrid[key] = list; }
                    list.Add(idx);
                }
        }

        private Vector2 ResolvePlayerMovementWithCollision(Vector2 prevXZ, Vector2 desiredXZ)
        {
            if (!_colInitialized) InitializeWorldCollision();
            var delta = desiredXZ - prevXZ; var dist = delta.Length();
            if (dist < 1e-5f) return prevXZ;
            var steps = Math.Clamp((int)MathF.Ceiling(dist / 0.18f), 1, 12);
            var stepVec = delta / steps; var pos = prevXZ;
            QueryNearbyStaticSegments(desiredXZ, PlayerColRadiusM + WallMinHalfThickM + dist + 1.8f);
            CollectDynamicWallSegments(desiredXZ);
            Span<MovementObstacleCircle> campProps = stackalloc MovementObstacleCircle[64];
            var campCount = CollectPlayerCampPropObstacles(desiredXZ, campProps);
            var moveDir = delta / dist;
            for (var s = 0; s < steps; s++)
            {
                var stepPrev = pos; pos += stepVec;
                if (campCount > 0) ApplyCampPropSlideAndClearance(ref pos, moveDir, campProps, campCount);
                for (var iter = 0; iter < 4; iter++)
                {
                    for (var i = 0; i < _colQueryScratch.Count; i++)
                    {
                        var idx = _colQueryScratch[i]; var seg = _colSegs[idx];
                        if (_hasEnterableWallsNear && !seg.IsFence) continue;
                        if (!ShouldBypassFence(seg, idx)) PushCircleOutOfSegment(ref pos, stepPrev, in seg, PlayerColRadiusM + seg.HalfThicknessM);
                    }
                    for (var i = 0; i < _dynamicWallScratch.Count; i++)
                    {
                        var seg = _dynamicWallScratch[i];
                        if (!ShouldBypassFence(seg, -2)) PushCircleOutOfSegment(ref pos, stepPrev, in seg, PlayerColRadiusM + seg.HalfThicknessM);
                    }
                }
            }
            return pos;
        }

        private int CollectPlayerCampPropObstacles(Vector2 centerXZ, Span<MovementObstacleCircle> dest)
        {
            var count = 0;
            var sceneProps = _squadVisuals.GetCampPropObstacles(centerXZ.X, centerXZ.Y, out var sCnt);
            for (var i = 0; i < sCnt && count < dest.Length; i++) dest[count++] = sceneProps[i];
            var b = _cachedPlaytest?.Base; if (b == null) return count;
            if (b.PowerNodes != null) for (var i = 0; i < b.PowerNodes.Count && count < dest.Length; i++) dest[count++] = new MovementObstacleCircle(b.PowerNodes[i].X, b.PowerNodes[i].Z, 1.20f);
            if (b.Fires != null) for (var i = 0; i < b.Fires.Count && count < dest.Length; i++) dest[count++] = new MovementObstacleCircle(b.Fires[i].X, b.Fires[i].Z, 1.15f);
            if (b.PlacedPieces != null) for (var i = 0; i < b.PlacedPieces.Count && count < dest.Length; i++) if (!string.Equals(b.PlacedPieces[i].PieceId, "floor", StringComparison.OrdinalIgnoreCase) && !string.Equals(b.PlacedPieces[i].PieceId, "barricade", StringComparison.OrdinalIgnoreCase)) dest[count++] = new MovementObstacleCircle(b.PlacedPieces[i].X, b.PlacedPieces[i].Z, 1.22f);
            return count;
        }

        private static void ApplyCampPropSlideAndClearance(ref Vector2 pos, Vector2 moveDir, ReadOnlySpan<MovementObstacleCircle> props, int count)
        {
            float px = pos.X, pz = pos.Y;
            if (GodotRealisticMovementHabits.ComputeObstacleAvoidance2D(px, pz, moveDir.X, moveDir.Y, props, count, PlayerColRadiusM, out var avX, out var avZ))
            { px += avX * 0.14f; pz += avZ * 0.14f; }
            GodotRealisticMovementHabits.ResolveObstacleHardClearance2D(ref px, ref pz, props, count, PlayerColRadiusM);
            pos = new Vector2(px, pz);
        }

        private bool ShouldBypassFence(in WorldCollisionSegment seg, int segIdx) =>
            seg.IsFence && ((_isVaulting && segIdx == _vaultIgnoredSegIdx) || _playerJumpOffsetY >= seg.HeightM * 0.65f);

        private static void PushCircleOutOfSegment(ref Vector2 pos, Vector2 prev, in WorldCollisionSegment seg, float radius)
        {
            float abx = seg.Bx - seg.Ax, abz = seg.Bz - seg.Az, lenSq = abx * abx + abz * abz;
            if (lenSq < 1e-6f) return;
            var t = Math.Clamp(((pos.X - seg.Ax) * abx + (pos.Y - seg.Az) * abz) / lenSq, 0f, 1f);
            float cx = seg.Ax + abx * t, cz = seg.Az + abz * t, dx = pos.X - cx, dz = pos.Y - cz, d2 = dx * dx + dz * dz;
            if (d2 >= radius * radius) return;
            if (d2 > 1e-6f) { var d = MathF.Sqrt(d2); pos += new Vector2(dx / d, dz / d) * (radius - d); return; }
            var invL = 1f / MathF.Sqrt(lenSq); float nx = -abz * invL, nz = abx * invL;
            if ((prev.X - cx) * nx + (prev.Y - cz) * nz < 0f) { nx = -nx; nz = -nz; }
            pos = new Vector2(cx + nx * radius, cz + nz * radius);
        }

        private void QueryNearbyStaticSegments(Vector2 centerXZ, float radiusM)
        {
            _colQueryScratch.Clear(); _colSeenScratch.Clear();
            int minGx = (int)MathF.Floor((centerXZ.X - radiusM) / ColGridCellM), maxGx = (int)MathF.Floor((centerXZ.X + radiusM) / ColGridCellM);
            int minGz = (int)MathF.Floor((centerXZ.Y - radiusM) / ColGridCellM), maxGz = (int)MathF.Floor((centerXZ.Y + radiusM) / ColGridCellM);
            for (var gx = minGx; gx <= maxGx; gx++)
                for (var gz = minGz; gz <= maxGz; gz++)
                    if (_colGrid.TryGetValue(((long)gx << 32) | (uint)gz, out var bucket))
                        for (var i = 0; i < bucket.Count; i++) if (_colSeenScratch.Add(bucket[i])) _colQueryScratch.Add(bucket[i]);
        }

        private void CollectDynamicWallSegments(Vector2 centerXZ)
        {
            _dynamicWallScratch.Clear();
            _enterableWallBuf.Clear();
            _main?.EnterableBuildings?.CollectNearbyWallSegments(centerXZ.X, centerXZ.Y, 24f, _enterableWallBuf);
            _hasEnterableWallsNear = _enterableWallBuf.Count > 0;
            for (var i = 0; i < _enterableWallBuf.Count; i++)
            {
                var w = _enterableWallBuf[i];
                if (w.IsDoorwayOpen) continue;
                // Thin padding on enterable walls so the player clears ~1.0 m doorways (front + interior) instead of needing 1.34 m.
                var halfT = MathF.Max(0.08f, w.HalfThickness);
                _dynamicWallScratch.Add(new WorldCollisionSegment(w.Ax, w.Az, w.Bx, w.Bz, 3.4f, false, halfT));
            }
            ExternalWallSegmentsProvider?.Invoke(centerXZ, 16f, _dynamicWallScratch);
            CollectPlacedBaseWallSegments(centerXZ);
        }

        private void CollectPlacedBaseWallSegments(Vector2 centerXZ)
        {
            var pieces = _cachedPlaytest?.Base?.PlacedPieces; if (pieces == null) return;
            for (var i = 0; i < pieces.Count; i++)
            {
                var pc = pieces[i]; if (string.Equals(pc.PieceId, "floor", StringComparison.OrdinalIgnoreCase)) continue;
                if ((pc.X - centerXZ.X) * (pc.X - centerXZ.X) + (pc.Z - centerXZ.Y) * (pc.Z - centerXZ.Y) > 225f) continue;
                var isFence = string.Equals(pc.PieceId, "barricade", StringComparison.OrdinalIgnoreCase);
                var halfLen = isFence ? 1.3f : 1.6f; var rad = Mathf.DegToRad(pc.YawDeg);
                float rx = MathF.Cos(rad) * halfLen, rz = -MathF.Sin(rad) * halfLen;
                _dynamicWallScratch.Add(new WorldCollisionSegment(pc.X - rx, pc.Z - rz, pc.X + rx, pc.Z + rz, isFence ? 1.35f : 2.4f, isFence, isFence ? 0.14f : WallMinHalfThickM));
            }
        }

        private void TryTriggerSpaceJumpOrVault()
        {
            if (_buildModeActive || _driveCtrl.IsActive || IsDirectInputBlockedByUi() || _isVaulting) return;
            var groundY = SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y);
            var fwd = new Vector3(MathF.Sin(_directVisualYaw), 0f, MathF.Cos(_directVisualYaw));
            if (_main?.TraversalVehicles?.TryHandleSpaceVaultOrClimb(new Vector3(_directPosXZ.X, groundY, _directPosXZ.Y), fwd) == true)
            {
                (_actors as GodotRealActorSystem)?.TriggerOneShotActionClip(VaultAnimClips, VaultDurationSec);
                _audio.PlayCue("ui_click");
                _lastActionToast = "Traversal Vault / Climb [Space]";
                return;
            }
            if (TryFindFenceAhead(new Vector2(fwd.X, fwd.Z), VaultDetectRangeM, out var segIdx, out var hitPt, out var seg))
            {
                StartFenceVault(segIdx, hitPt, new Vector2(fwd.X, fwd.Z), in seg);
                return;
            }
            if (_playerJumpOffsetY > 0.04f || _playerVertVel > 0.05f) return;
            _playerVertVel = JumpInitialVelMps;
            (_actors as GodotRealActorSystem)?.TriggerOneShotActionClip(JumpAnimClips, 0.42f);
            _audio.PlayCue("ui_click");
        }

        private bool TryFindFenceAhead(Vector2 fwdXZ, float rangeM, out int hitIdx, out Vector2 hitPt, out WorldCollisionSegment hitSeg)
        {
            hitIdx = -1; hitPt = Vector2.Zero; hitSeg = default;
            if (!_colInitialized) InitializeWorldCollision();
            QueryNearbyStaticSegments(_directPosXZ, rangeM + 2f);
            var bestT = rangeM;
            for (var i = 0; i < _colQueryScratch.Count; i++)
            {
                var idx = _colQueryScratch[i]; var seg = _colSegs[idx];
                if (!seg.IsFence) continue;
                if (TryIntersectRay2DSegment(_directPosXZ, fwdXZ, bestT, in seg, out var t)) { bestT = t; hitIdx = idx; hitPt = _directPosXZ + fwdXZ * t; hitSeg = seg; }
            }
            return hitIdx >= 0;
        }

        private void StartFenceVault(int segIdx, Vector2 hitPt, Vector2 fwdXZ, in WorldCollisionSegment seg)
        {
            float abx = seg.Bx - seg.Ax, abz = seg.Bz - seg.Az;
            var invL = 1f / MathF.Max(0.01f, MathF.Sqrt(abx * abx + abz * abz));
            var crossN = new Vector2(-abz * invL, abx * invL);
            if (crossN.Dot(fwdXZ) < 0f) crossN = -crossN;
            _vaultStartXZ = _directPosXZ;
            var desiredEnd = hitPt + crossN * MathF.Max(1.05f, VaultClearDistM - (hitPt - _directPosXZ).Length() * 0.4f);
            _vaultIgnoredSegIdx = segIdx;
            _isVaulting = true; _vaultElapsed = 0f; _playerVertVel = 0f; _directMoveTargetXZ = null;
            _vaultEndXZ = ResolvePlayerMovementWithCollision(hitPt, desiredEnd);
            _directVisualYaw = MathF.Atan2(crossN.X, crossN.Y);
            (_actors as GodotRealActorSystem)?.TriggerOneShotActionClip(VaultAnimClips, VaultDurationSec);
            _audio.PlayCue("ui_click");
            _lastActionToast = "Vaulted Fence [Space]";
        }

        private void StepJumpAndVault(float dt)
        {
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            _collisionAnimClock += cdt;
            GodotCompanionVisuals.FenceClearanceSolver ??= ResolveK9FenceClearance;
            var liveFrame = _main?.LastFrame;
            var pXZ = _directPoseInitialized ? _directPosXZ : (liveFrame?.Player != null ? new Vector2(liveFrame.Player.X, liveFrame.Player.Z) : _directPosXZ);
            if (liveFrame != null && _squadVisuals.StabilizeEngagedZombies(liveFrame, pXZ, cdt) && liveFrame.FixedTick != _lastZombieFixTick)
            { _lastZombieFixTick = liveFrame.FixedTick; _actors?.SyncFrame(liveFrame, _scene?.Terrain, _collisionAnimClock); }
            if (_isVaulting)
            {
                _vaultElapsed += cdt;
                var u = Math.Clamp(_vaultElapsed / VaultDurationSec, 0f, 1f);
                _directPosXZ = _vaultStartXZ.Lerp(_vaultEndXZ, u);
                _playerJumpOffsetY = MathF.Sin(u * MathF.PI) * VaultPeakHeightM;
                _directMoving = true; _directSpeedMps = DirectSprintSpeedMps;
                if (u >= 1f) { _isVaulting = false; _vaultIgnoredSegIdx = -1; _playerJumpOffsetY = 0f; }
                return;
            }
            if (_playerJumpOffsetY <= 0f && _playerVertVel <= 0f) return;
            _playerVertVel += JumpGravityMps2 * cdt;
            _playerJumpOffsetY += _playerVertVel * cdt;
            if (_playerJumpOffsetY <= 0f) { _playerJumpOffsetY = 0f; _playerVertVel = 0f; }
        }

        private bool ResolveK9FenceClearance(ref float dogX, ref float dogZ, float prevX, float prevZ, float playerX, float playerZ)
        {
            if (!_colInitialized) InitializeWorldCollision();
            QueryNearbyStaticSegments(new Vector2(dogX, dogZ), 3.4f);
            var adjusted = false;
            for (var i = 0; i < _colQueryScratch.Count; i++)
            {
                var seg = _colSegs[_colQueryScratch[i]];
                if (!seg.IsFence) continue;
                if (GodotCompanionVisuals.PushCompanionClearOfFenceSegment(ref dogX, ref dogZ, prevX, prevZ, seg.Ax, seg.Az, seg.Bx, seg.Bz, 0.88f))
                    adjusted = true;
            }
            return adjusted;
        }

        private void ResolveLiveShotHitscan(Vector3? aimPoint, bool isMelee)
        {
            var groundY = SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y) + _playerJumpOffsetY;
            var originBase = new Vector3(_directPosXZ.X, groundY + 1.38f, _directPosXZ.Y);
            Vector3 muzzlePos, aimDir;
            if (ActiveCameraControlMode == GodotCameraControlMode.FirstPerson && _camera?.Camera != null)
            {
                aimDir = _camera.EyeLookDirection;
                muzzlePos = _camera.Camera.GlobalPosition + aimDir * 0.45f + Vector3.Down * 0.14f;
            }
            else if (aimPoint.HasValue)
            {
                var delta = (aimPoint.Value + Vector3.Up * 1.15f) - originBase;
                aimDir = delta.LengthSquared() > 1e-4f ? delta.Normalized() : new Vector3(MathF.Sin(_directVisualYaw), 0f, MathF.Cos(_directVisualYaw));
                _directVisualYaw = MathF.Atan2(aimDir.X, aimDir.Z);
                muzzlePos = originBase + aimDir * 0.45f;
            }
            else
            {
                aimDir = new Vector3(MathF.Sin(_directVisualYaw), 0f, MathF.Cos(_directVisualYaw));
                muzzlePos = originBase + aimDir * 0.45f;
            }

            var maxRange = isMelee ? 2.65f : 48.0f;
            var bestDist = maxRange;
            var impactPos = muzzlePos + aimDir * MathF.Min(maxRange, 28f);
            if (_physicsNav.TryRaycastWorld(muzzlePos, muzzlePos + aimDir * maxRange, out var wHit, out _, out _))
            { var wd = muzzlePos.DistanceTo(wHit); if (wd < bestDist) { bestDist = wd; impactPos = wHit; } }
            if (TryRaycastStaticWalls3D(muzzlePos, aimDir, bestDist, out var segDist, out var segHit))
            { bestDist = segDist; impactPos = segHit; }

            var hitEnemy = TryHitscanLiveZombies(muzzlePos, aimDir, bestDist, isMelee ? 1.15f : 0.62f, out var enemyId, out var enemyImpact, out var enemyHead);
            _hasLiveShotResult = true; _liveShotMuzzlePos = muzzlePos;
            _liveShotHitEnemy = hitEnemy; _liveShotHitEnemyId = hitEnemy ? enemyId : -1;
            _liveShotImpactPos = hitEnemy ? enemyImpact : impactPos; _liveShotHitEnemyHeadPos = enemyHead;
            if (!hitEnemy) { var gy = SampleWalkableGroundY(_liveShotImpactPos.X, _liveShotImpactPos.Z); if (_liveShotImpactPos.Y < gy + 0.05f) _liveShotImpactPos.Y = gy + 0.05f; }
        }

        private bool TryRaycastStaticWalls3D(Vector3 origin, Vector3 dir, float maxDist, out float hitDist, out Vector3 hitPos)
        {
            hitDist = maxDist; hitPos = Vector3.Zero;
            var horiz = new Vector2(dir.X, dir.Z); var hLen = horiz.Length();
            if (hLen < 1e-4f) return false;
            var dir2 = horiz / hLen; var max2D = maxDist * hLen;
            var qCenter = new Vector2(origin.X, origin.Z) + dir2 * MathF.Min(max2D * 0.5f, 18f);
            QueryNearbyStaticSegments(qCenter, MathF.Min(max2D * 0.5f + 4f, 28f));
            CollectDynamicWallSegments(qCenter);
            var hitAny = false;
            for (var i = 0; i < _colQueryScratch.Count; i++)
            {
                var seg = _colSegs[_colQueryScratch[i]];
                if (_hasEnterableWallsNear && !seg.IsFence) continue;
                hitAny |= TestRayAgainstWallSeg(origin, dir, dir2, hLen, max2D, in seg, ref hitDist, ref hitPos);
            }
            for (var i = 0; i < _dynamicWallScratch.Count; i++)
                hitAny |= TestRayAgainstWallSeg(origin, dir, dir2, hLen, max2D, _dynamicWallScratch[i], ref hitDist, ref hitPos);
            return hitAny;
        }

        private bool TestRayAgainstWallSeg(Vector3 origin, Vector3 dir, Vector2 dir2, float hLen, float max2D, in WorldCollisionSegment seg, ref float hitDist, ref Vector3 hitPos)
        {
            if (!TryIntersectRay2DSegment(new Vector2(origin.X, origin.Z), dir2, max2D, in seg, out var t2D)) return false;
            var t3D = t2D / hLen;
            if (t3D >= hitDist) return false;
            var pt = origin + dir * t3D; var gy = SampleWalkableGroundY(pt.X, pt.Z);
            if (pt.Y < gy - 0.2f || pt.Y > gy + seg.HeightM) return false;
            hitDist = t3D; hitPos = pt;
            return true;
        }

        private bool TryHitscanLiveZombies(Vector3 origin, Vector3 dir, float maxDist, float radiusM, out int hitId, out Vector3 hitPos, out Vector3 headPos)
        {
            hitId = -1; hitPos = Vector3.Zero; headPos = Vector3.Zero;
            var zombies = _main?.LastFrame?.Zombies;
            if (zombies == null || zombies.Count == 0) return false;
            var bestT = maxDist;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i]; var zy = SampleWalkableGroundY(z.X, z.Z);
                var center = new Vector3(z.X, zy + 1.05f, z.Z);
                var proj = (center - origin).Dot(dir);
                if (proj < 0.25f || proj >= bestT) continue;
                var closest = origin + dir * proj;
                float dx = closest.X - center.X, dz = closest.Z - center.Z;
                if (dx * dx + dz * dz > radiusM * radiusM || closest.Y < zy - 0.1f || closest.Y > zy + 2.05f) continue;
                bestT = proj; hitId = z.Id; hitPos = closest; headPos = new Vector3(z.X, zy + 2.08f, z.Z);
            }
            return hitId >= 0;
        }

        private static bool TryIntersectRay2DSegment(Vector2 origin, Vector2 dir, float maxT, in WorldCollisionSegment seg, out float hitT)
        {
            hitT = 0f;
            float sx = seg.Bx - seg.Ax, sz = seg.Bz - seg.Az;
            var denom = dir.X * sz - dir.Y * sx;
            if (MathF.Abs(denom) < 1e-5f) return false;
            float qx = seg.Ax - origin.X, qz = seg.Az - origin.Y;
            var t = (qx * sz - qz * sx) / denom;
            var u = (qx * dir.Y - qz * dir.X) / denom;
            if (t < 0.05f || t > maxT || u < 0f || u > 1f) return false;
            hitT = t;
            return true;
        }

        private void AlignCombatRecentFxToLiveShot(List<PlaytestFxEventDto> recentFx)
        {
            if (recentFx == null || recentFx.Count == 0) return;
            // Snap the recentFx tracer onto the live Glock barrel tip, not the eye-height hitscan origin that drew a beam above/behind the gun.
            if (_main?.Ballistics is { } bal && bal.LastTracerStart != Vector3.Zero) { _liveShotMuzzlePos = bal.LastTracerStart; _liveShotImpactPos = bal.LastTracerEnd; }
            for (var i = 0; i < recentFx.Count; i++)
            {
                var ev = recentFx[i];
                if (ev.Id <= _lastAlignedFxId) continue;
                _lastAlignedFxId = ev.Id;
                if (!_hasLiveShotResult) continue;
                ev.X1 = _liveShotMuzzlePos.X; ev.Y1 = _liveShotMuzzlePos.Y; ev.Z1 = _liveShotMuzzlePos.Z;
                ev.X2 = _liveShotImpactPos.X; ev.Y2 = _liveShotImpactPos.Y; ev.Z2 = _liveShotImpactPos.Z;
            }
        }

        private bool HasRealVehicleWithinRange(Vector2 posXZ, float maxDistM)
        {
            var r2 = maxDistM * maxDistM;
            var owned = _main?.GameStartApplier?.ActiveGameStart?.OwnedVehicles;
            if (owned != null) for (var i = 0; i < owned.Count; i++) if ((owned[i].X - posXZ.X) * (owned[i].X - posXZ.X) + (owned[i].Z - posXZ.Y) * (owned[i].Z - posXZ.Y) <= r2) return true;
            if ((_actors as GodotRealActorSystem)?.WalkableSurface?.TryFindNearestParkedVehicle(posXZ.X, posXZ.Y, maxDistM, false, out _) == true) return true;
            var cars = _main?.LastFrame?.Cars;
            if (cars != null) for (var i = 0; i < cars.Count; i++) if ((cars[i].X - posXZ.X) * (cars[i].X - posXZ.X) + (cars[i].Z - posXZ.Y) * (cars[i].Z - posXZ.Y) <= r2) return true;
            var agents = _main?.AutonomousTraffic?.Agents;
            if (agents != null) for (var i = 0; i < agents.Count; i++) if ((agents[i].X - posXZ.X) * (agents[i].X - posXZ.X) + (agents[i].Z - posXZ.Y) * (agents[i].Z - posXZ.Y) <= r2) return true;
            return false;
        }
    }
}
