// GodotMountedDrivingController.cs — Interactive WASD vehicle driving & horse riding controller
// with Shift boost/gallop, L headlights toggle, ground-slope pitch/roll alignment, boulevard
// right-lane keeping / refuge-bollard median guard, deferred pre-draw vehicle visibility/pose lock
// (prevents SyncFromSnapshot pose snap-back & frustum/occlusion culling), and chase camera.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public readonly struct DrivenStepReport
    {
        public readonly float StartX, StartZ, EndX, EndY, EndZ;
        public readonly float DistanceMovedM, SpeedKmh, PitchDeg, RollDeg, GroundDeltaM;
        public readonly bool HeadlightsOn, IsBraking, MountedHorse;

        public DrivenStepReport(
            float sx, float sz, float ex, float ey, float ez,
            float dist, float kmh, float pitchDeg, float rollDeg, float groundDelta,
            bool lights, bool braking, bool horse)
        {
            StartX = sx; StartZ = sz; EndX = ex; EndY = ey; EndZ = ez;
            DistanceMovedM = dist; SpeedKmh = kmh; PitchDeg = pitchDeg; RollDeg = rollDeg;
            GroundDeltaM = groundDelta; HeadlightsOn = lights; IsBraking = braking; MountedHorse = horse;
        }
    }

    public sealed partial class GodotMountedDrivingController
    {
        private const float FixedStepSec = 0.05f;
        private const float VehAccel = 16.5f, VehBrake = 20.0f, VehDrag = 3.2f;
        private const float VehMaxFwd = 15.0f, VehBoostFwd = 22.0f, VehMaxRev = -6.0f;
        private const float HorseAccel = 9.0f, HorseMaxTrot = 8.5f, HorseMaxGallop = 13.8f;
        private const float BoulevardTargetLaneM = 2.80f, MedianGuardHalfWidthM = 1.65f;
        private static readonly Aabb VehicleSafeAabb = new(new Vector3(-4.5f, -2.0f, -5.5f), new Vector3(9.0f, 6.0f, 11.0f));

        private bool _active, _isHorse, _initialized, _headlightsOn = true, _isBraking, _isBoosting;
        private bool _hasRegisteredVehicle, _hasLastAnchor, _deferredPoseQueued, _hasCallable;
        private float _posX, _posY, _posZ, _yawRad, _pitchRad, _rollRad, _speedMps;
        private float _audioCooldown, _simSyncAccum, _registeredVehicleYawRad;
        private Vector2 _chaseFocusXZ, _lastAnchorXZ;
        private Vector3 _registeredVehiclePos;
        private Node3D _cachedVehicleRoot;
        private MeshInstance3D _cachedVehicleMesh;
        private Aabb _cachedVehicleLocalAabb = new(new Vector3(-0.95f, 0.05f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f));
        private Callable _enforcePoseCallable;

        public bool IsActive => _active;
        public bool IsHorse => _isHorse;
        public bool IsHorseMounted => _active && _isHorse;
        public bool ShouldHideSeatedPlayer => IsActive && !IsHorseMounted;
        public bool HeadlightsOn => _active && !_isHorse && _headlightsOn;
        public bool HeadlightsSwitchOn => _headlightsOn;
        public Aabb ActiveVehicleLocalAabb => _cachedVehicleLocalAabb;
        public bool IsBraking => _isBraking;
        public bool IsBoosting => _isBoosting;
        public float SpeedMps => _speedMps;
        public float SpeedKmh => MathF.Abs(_speedMps) * 3.6f;
        public Vector3 Position => new(_posX, _posY, _posZ);
        public float YawRad => _yawRad;
        public float PitchRad => _pitchRad;
        public float RollRad => _rollRad;
        public bool HasRegisteredVehicle => _hasRegisteredVehicle;
        public Vector3 RegisteredVehiclePos => _registeredVehiclePos;
        public float RegisteredVehicleYawRad => _registeredVehicleYawRad;
        public float RegisteredVehiclePitchRad { get; private set; }
        public float RegisteredVehicleRollRad { get; private set; }
        public float SlopeWheelLiftM { get; private set; }
        public bool IsNearBuildingOrColliding { get; private set; }
        public bool JustExitedVehicle { get; private set; }
        public Vector3 LastExitPosition { get; private set; }

        public void RegisterParkedVehicle(Vector3 worldPos, float yawRad) =>
            RegisterOwnedParkedVehicle(worldPos, yawRad, ActiveVehicleKind, ActiveVehicleDisplayName, ActiveFuelPct, isPrimary: true);

        public void ClearRegisteredVehicle()
        {
            _hasRegisteredVehicle = false;
            _initialized = false;
            _speedMps = 0f;
            ClearParkedVehiclesRegistry();
            if (!_active) _registeredVehiclePos = Vector3.Zero;
        }

        public bool TryFindNearestDrivableVehicle(Vector3 playerPos, float maxDistM, out Vector3 vehPos, out float vehYaw)
        {
            if (TryFindNearestEnterableVehicle(new Vector2(playerPos.X, playerPos.Z), playerPos.Y, maxDistM, null, null, null, out var cand))
            {
                vehPos = cand.Position;
                vehYaw = cand.YawRad;
                return true;
            }
            if (_hasRegisteredVehicle && maxDistM > 0f)
            {
                var dx = _registeredVehiclePos.X - playerPos.X;
                var dz = _registeredVehiclePos.Z - playerPos.Z;
                if (dx * dx + dz * dz <= maxDistM * maxDistM)
                {
                    vehPos = _registeredVehiclePos;
                    vehYaw = _registeredVehicleYawRad;
                    return true;
                }
            }
            vehPos = Vector3.Zero;
            vehYaw = 0f;
            return false;
        }

        public bool ToggleHeadlights(GodotAudioBridge audio)
        {
            _headlightsOn = !_headlightsOn;
            audio?.PlayCue("ui_click");
            return _headlightsOn;
        }

        public void SyncMountState(PlaytestWorldMetaSnapshot meta, Vector2 anchorXZ, float anchorYawRad, float groundY)
        {
            JustExitedVehicle = false;
            var inVeh = meta != null && meta.InVehicle;
            var horse = !inVeh && meta != null && meta.MountedHorse;
            var nowActive = inVeh || horse;
            var anchorTeleported = _hasLastAnchor && (anchorXZ - _lastAnchorXZ).LengthSquared() > 80f * 80f;
            _lastAnchorXZ = anchorXZ;
            _hasLastAnchor = true;

            if (nowActive && (!_active || !_initialized || anchorTeleported || _entryPreparedForMount))
            {
                _bumperContact = default;
                _contactRelease = 0f;
                var useReg = inVeh && _hasRegisteredVehicle && (_entryPreparedForMount || IsWithinRegisteredVehicleRange(anchorXZ, 12f));
                _entryPreparedForMount = false;
                _posX = useReg ? _registeredVehiclePos.X : anchorXZ.X;
                _posY = useReg ? _registeredVehiclePos.Y : groundY;
                _posZ = useReg ? _registeredVehiclePos.Z : anchorXZ.Y;
                _yawRad = useReg ? _registeredVehicleYawRad : anchorYawRad;
                ResolveObstaclesAt(ref _posX, ref _posZ, _posX, _posZ, horse ? HorseBldgPadM : CarBldgPadM, horse ? HorseFencePadM : CarFencePadM, out _, out _, out _);
                _pitchRad = 0f; _rollRad = 0f; _speedMps = 0f;
                _chaseFocusXZ = new Vector2(_posX, _posZ);
                if (inVeh)
                {
                    _hasRegisteredVehicle = true;
                    _registeredVehiclePos = new Vector3(_posX, _posY, _posZ);
                    _registeredVehicleYawRad = _yawRad;
                    EnsureActiveParkedVehicleForMount(_registeredVehiclePos, _yawRad);
                }
                _initialized = true;
            }
            else if (!nowActive && _active && !_isHorse)
            {
                _hasRegisteredVehicle = true;
                _registeredVehiclePos = new Vector3(_posX, _posY, _posZ);
                _registeredVehicleYawRad = _yawRad;
                RegisteredVehiclePitchRad = _pitchRad;
                RegisteredVehicleRollRad = _rollRad;
                CompleteExitToRegistry();
                LastExitPosition = ResolveSafeExitPosition(_posX, _posY, _posZ, _yawRad);
                JustExitedVehicle = true;
            }
            if (!nowActive) { _speedMps = 0f; _isBraking = false; _isBoosting = false; }
            _active = nowActive;
            _isHorse = horse;
        }

        private bool IsWithinRegisteredVehicleRange(Vector2 xz, float maxDistM)
        {
            var dx = _registeredVehiclePos.X - xz.X;
            var dz = _registeredVehiclePos.Z - xz.Y;
            return dx * dx + dz * dz <= maxDistM * maxDistM;
        }

        public void UpdateInteractive(
            float dt,
            bool allowInput,
            GameSimWorldHost simHost,
            WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler sampler,
            ZomberaCameraController camera,
            GodotAudioBridge audio)
        {
            if (!_active || dt <= 0f) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.1f);

            var throttle = 0f;
            var steer = 0f;
            var boost = false;
            if (allowInput)
            {
                if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) throttle += 1f;
                if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) throttle -= 1f;
                if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) steer += 1f;
                if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) steer -= 1f;
                boost = Input.IsKeyPressed(Key.Shift);
            }

            IntegrateMotion(throttle, steer, boost, clampedDt, simHost?.Scene, terrain, sampler, audio);
            SyncSimPlayerIfNeeded(simHost, clampedDt, force: false);
            UpdateChaseCamera(camera, clampedDt, snapImmediate: false);
            ScheduleActiveVehiclePoseLock(camera);
        }

        public DrivenStepReport StepProgrammatic(
            float throttle,
            float steer,
            float seconds,
            bool boost,
            GameSimWorldHost simHost,
            WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler sampler,
            ZomberaCameraController camera,
            GodotAudioBridge audio)
        {
            var duration = Math.Clamp(seconds <= 0f ? 0.6f : seconds, 0.1f, 3.0f);
            var startX = _posX;
            var startZ = _posZ;
            var remaining = duration;
            var scene = simHost?.Scene;

            while (remaining > 0.001f)
            {
                var step = MathF.Min(FixedStepSec, remaining);
                IntegrateMotion(Math.Clamp(throttle, -1f, 1f), Math.Clamp(steer, -1f, 1f), boost, step, scene, terrain, sampler, audio);
                remaining -= step;
            }

            SyncSimPlayerIfNeeded(simHost, duration, force: true);
            UpdateChaseCamera(camera, MathF.Min(0.25f, duration), snapImmediate: true);
            ScheduleActiveVehiclePoseLock(camera);

            var groundCheck = SampleGround(terrain, sampler, _posX, _posZ);
            var dx = _posX - startX;
            var dz = _posZ - startZ;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            return new DrivenStepReport(
                startX, startZ, _posX, _posY, _posZ, dist, SpeedKmh,
                Mathf.RadToDeg(_pitchRad), Mathf.RadToDeg(_rollRad),
                MathF.Abs(_posY - groundCheck), _headlightsOn, _isBraking, _isHorse);
        }

        public string BuildHudSpeedTag()
        {
            if (!_active) return "";
            if (_isHorse)
                return $"HORSE {SpeedKmh:F0} km/h{(_isBoosting ? " [GALLOP]" : "")}";
            var lightTag = _headlightsOn ? "HL:ON" : "HL:OFF";
            return $"VEH {SpeedKmh:F0} km/h [{lightTag}{(_isBraking ? " BRAKE" : "")}]";
        }

        private void IntegrateMotion(
            float throttle, float steer, bool boost, float dt, LoadedWorldSimScene scene,
            WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, GodotAudioBridge audio)
        {
            if (_impactAudioCooldown > 0f) _impactAudioCooldown = MathF.Max(0f, _impactAudioCooldown - dt);
            _isBoosting = boost && throttle > 0.1f;
            var maxFwd = _isHorse
                ? (_isBoosting ? HorseMaxGallop : HorseMaxTrot)
                : (_isBoosting ? VehBoostFwd : VehMaxFwd);
            var accel = _isHorse ? HorseAccel : VehAccel;

            _isBraking = (throttle < -0.05f && _speedMps > 0.4f) || _speedMps < -0.25f;
            if (throttle > 0.05f)
                _speedMps = MathF.Min(maxFwd, _speedMps + accel * throttle * (_isBoosting ? 1.35f : 1f) * dt);
            else if (throttle < -0.05f)
                _speedMps = MathF.Max(VehMaxRev, _speedMps + (_speedMps > 0.2f ? VehBrake : accel * 0.7f) * throttle * dt);
            else
            {
                var dragStep = VehDrag * dt;
                _speedMps = MathF.Abs(_speedMps) <= dragStep ? 0f : _speedMps - MathF.Sign(_speedMps) * dragStep;
            }

            var turnFactor = Math.Clamp(MathF.Abs(_speedMps) / 3.5f, 0.25f, 1.0f);
            var dirSign = _speedMps >= -0.05f ? 1f : -1f;
            if (MathF.Abs(steer) > 0.01f && MathF.Abs(_speedMps) > 0.15f)
                _yawRad += steer * (_isHorse ? 2.35f : 1.85f) * turnFactor * dirSign * dt;

            EnsureBuildingIndex(scene?.Buildings);
            var fwdX = MathF.Sin(_yawRad);
            var fwdZ = MathF.Cos(_yawRad);
            _garageSampler = sampler;
            MoveWithObstacleCollision(fwdX, fwdZ, throttle, dt, audio);
            ApplyBoulevardLaneKeepAndMedianGuard(scene, steer, dt);
            fwdX = MathF.Sin(_yawRad);
            fwdZ = MathF.Cos(_yawRad);

            AlignToGroundSlope(terrain, sampler, fwdX, fwdZ);
            if (!_isHorse)
            {
                _hasRegisteredVehicle = true;
                _registeredVehiclePos = new Vector3(_posX, _posY, _posZ);
                _registeredVehicleYawRad = _yawRad;
                RegisteredVehiclePitchRad = _pitchRad;
                RegisteredVehicleRollRad = _rollRad;
                SyncActiveVehiclePoseToRegistry();
            }
            TickMovementAudio(audio, dt);
        }

        // Keeps driven sedans centered in the +2.8 m right driving lane on wide boulevards and gently
        // repels them away from center-median crosswalk refuge islands/bollards unless turning sharply.
        private void ApplyBoulevardLaneKeepAndMedianGuard(LoadedWorldSimScene scene, float steer, float dt)
        {
            if (_isHorse || scene == null || MathF.Abs(_speedMps) < 0.6f || MathF.Abs(steer) > 0.30f) return;
            var polys = scene.QueryPolylinesNear(_posX, _posZ, 18f);
            if (polys == null || polys.Count == 0) return;

            var fwd = new Vector2(MathF.Sin(_yawRad), MathF.Cos(_yawRad));
            var carXZ = new Vector2(_posX, _posZ);
            if (!TryFindClosestBoulevardSegment(polys, carXZ, fwd, out var closestPt, out var roadDir, out var widthM))
                return;

            var right = new Vector2(-roadDir.Y, roadDir.X);
            var latM = (carXZ - closestPt).Dot(right);
            var targetLane = Math.Clamp(widthM * 0.25f, 2.68f, 2.95f);
            var halfRoad = MathF.Max(4.5f, widthM * 0.5f - 1.15f);
            if (MathF.Abs(latM) > halfRoad) return;

            var inMedianZone = latM > -MedianGuardHalfWidthM && latM < BoulevardTargetLaneM - 0.15f;
            if (!inMedianZone && MathF.Abs(steer) > 0.14f) return;

            var desiredLat = latM >= -MedianGuardHalfWidthM ? targetLane : -targetLane;
            var latErr = desiredLat - latM;
            var nudge = Math.Clamp(latErr, -1.8f, 1.8f) * Math.Clamp(dt * (inMedianZone ? 4.8f : 2.6f), 0f, 0.45f);
            _posX += right.X * nudge;
            _posZ += right.Y * nudge;

            var roadYaw = MathF.Atan2(roadDir.X, roadDir.Y);
            var yawErr = WrapAngle(roadYaw - _yawRad);
            _yawRad += Math.Clamp(yawErr, -1.6f * dt, 1.6f * dt);
        }

        private static bool TryFindClosestBoulevardSegment(
            IReadOnlyList<RoadPolyline> polys, Vector2 carXZ, Vector2 fwd,
            out Vector2 bestPt, out Vector2 bestDir, out float bestWidth)
        {
            bestPt = Vector2.Zero; bestDir = Vector2.Zero; bestWidth = 0f;
            var bestDistSq = 100f;
            var found = false;
            for (var i = 0; i < polys.Count; i++)
            {
                var p = polys[i];
                if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane || p.widthMeters < 9.0f) continue;
                for (var k = 0; k + 1 < p.pointsXZ.Count; k++)
                {
                    var a = new Vector2(p.pointsXZ[k].x, p.pointsXZ[k].y);
                    var b = new Vector2(p.pointsXZ[k + 1].x, p.pointsXZ[k + 1].y);
                    var ab = b - a; var lenSq = ab.LengthSquared();
                    if (lenSq < 1f) continue;
                    var dir = ab / MathF.Sqrt(lenSq);
                    var dot = dir.Dot(fwd);
                    if (MathF.Abs(dot) < 0.72f) continue;
                    if (dot < 0f) dir = -dir;
                    var t = Math.Clamp((carXZ - a).Dot(ab) / lenSq, 0f, 1f);
                    var pt = a + ab * t;
                    var dSq = pt.DistanceSquaredTo(carXZ);
                    if (dSq < bestDistSq) { bestDistSq = dSq; bestPt = pt; bestDir = dir; bestWidth = p.widthMeters; found = true; }
                }
            }
            return found;
        }

        private void ScheduleActiveVehiclePoseLock(ZomberaCameraController camera)
        {
            if (!_active || _isHorse) return;
            EnsureVehicleNodeBound(camera);
            ApplyLockedVehicleVisualPose();
            if (_deferredPoseQueued || _cachedVehicleRoot == null) return;
            if (!_hasCallable) { _enforcePoseCallable = Callable.From(EnforceDeferredVehiclePose); _hasCallable = true; }
            _deferredPoseQueued = true;
            _enforcePoseCallable.CallDeferred();
        }

        private void EnforceDeferredVehiclePose()
        {
            _deferredPoseQueued = false;
            if (!_active || _isHorse) return;
            ApplyLockedVehicleVisualPose();
        }

        private void EnsureVehicleNodeBound(ZomberaCameraController camera)
        {
            if (_cachedVehicleRoot != null && GodotObject.IsInstanceValid(_cachedVehicleRoot)) return;
            var root = camera?.Camera?.GetTree()?.Root;
            if (root == null) return;
            _cachedVehicleRoot = root.FindChild("PlaytestActiveVehicle", recursive: true, owned: false) as Node3D;
            if (_cachedVehicleRoot == null) return;
            _cachedVehicleMesh = _cachedVehicleRoot.GetNodeOrNull<MeshInstance3D>("VehicleGlbBody");
            _cachedVehicleLocalAabb = GodotVehicleLampAnchors.GetVisualLocalAabb(_cachedVehicleRoot, _cachedVehicleLocalAabb);
            if (_cachedVehicleMesh != null && GodotObject.IsInstanceValid(_cachedVehicleMesh))
            {
                _cachedVehicleMesh.CustomAabb = VehicleSafeAabb;
                _cachedVehicleMesh.ExtraCullMargin = 64f;
                _cachedVehicleMesh.IgnoreOcclusionCulling = true;
            }
        }

        private void ApplyLockedVehicleVisualPose()
        {
            if (_cachedVehicleRoot == null || !GodotObject.IsInstanceValid(_cachedVehicleRoot)) return;
            var basis = Basis.FromEuler(new Vector3(_pitchRad, _yawRad, _rollRad));
            _cachedVehicleRoot.Transform = new Transform3D(basis, new Vector3(_posX, _posY + SlopeWheelLiftM, _posZ));
            _cachedVehicleRoot.Visible = true;
            if (_cachedVehicleMesh != null && GodotObject.IsInstanceValid(_cachedVehicleMesh))
            {
                _cachedVehicleMesh.Visible = true;
                _cachedVehicleMesh.IgnoreOcclusionCulling = true;
                _cachedVehicleMesh.ExtraCullMargin = 64f;
            }
        }

        private void AlignToGroundSlope(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, float fwdX, float fwdZ)
        {
            var leftX = fwdZ;
            var leftZ = -fwdX;
            var halfLen = _isHorse ? 0.85f : 1.55f;
            var halfWid = _isHorse ? 0.35f : 0.90f;

            var yc = SampleGround(terrain, sampler, _posX, _posZ);
            var yfl = SampleGround(terrain, sampler, _posX + fwdX * halfLen + leftX * halfWid, _posZ + fwdZ * halfLen + leftZ * halfWid);
            var yfr = SampleGround(terrain, sampler, _posX + fwdX * halfLen - leftX * halfWid, _posZ + fwdZ * halfLen - leftZ * halfWid);
            var yrl = SampleGround(terrain, sampler, _posX - fwdX * halfLen + leftX * halfWid, _posZ - fwdZ * halfLen + leftZ * halfWid);
            var yrr = SampleGround(terrain, sampler, _posX - fwdX * halfLen - leftX * halfWid, _posZ - fwdZ * halfLen - leftZ * halfWid);

            var yf = (yfl + yfr) * 0.5f;
            var yr = (yrl + yrr) * 0.5f;
            var yLeft = (yfl + yrl) * 0.5f;
            var yRight = (yfr + yrr) * 0.5f;
            var yAvg = (yfl + yfr + yrl + yrr) * 0.25f;
            var yMaxCorner = MathF.Max(MathF.Max(yfl, yfr), MathF.Max(yrl, yrr));

            _posY = MathF.Max(yc, Math.Min(yc + 0.12f, MathF.Max(yAvg, yMaxCorner - 0.10f)));
            _pitchRad = Math.Clamp(MathF.Atan2(yr - yf, halfLen * 2f), -0.35f, 0.35f);
            _rollRad = Math.Clamp(MathF.Atan2(yLeft - yRight, halfWid * 2f), -0.30f, 0.30f);
            var slopeClear = MathF.Abs(MathF.Sin(_pitchRad)) * 0.28f + MathF.Abs(MathF.Sin(_rollRad)) * 0.22f;
            SlopeWheelLiftM = Math.Clamp(MathF.Max(0f, yMaxCorner - _posY - 0.08f) + slopeClear, 0f, 0.44f);
        }

        private void TickMovementAudio(GodotAudioBridge audio, float dt)
        {
            if (audio == null) return;
            audio.Spatial3D?.UpdateEngine(_active && !_isHorse, _isHorse, Position, SpeedKmh, dt);
            if (MathF.Abs(_speedMps) < 0.8f) return;
            _audioCooldown -= dt;
            if (_audioCooldown > 0f) return;
            if (_isHorse) audio.PlaySpatialCue("hoof_step", Position);
            else audio.PlayCue("engine_hum");
            _audioCooldown = _isHorse ? Math.Clamp(0.45f - SpeedKmh * 0.005f, 0.18f, 0.45f) : 0.38f;
        }

        private void SyncSimPlayerIfNeeded(GameSimWorldHost simHost, float dt, bool force)
        {
            if (simHost == null) return;
            _simSyncAccum += dt;
            if (!force && _simSyncAccum < 0.15f) return;
            _simSyncAccum = 0f;
            simHost.Step(new GameSimStepRequest
            {
                Ticks = 1, FocusX = _posX, FocusZ = _posZ, TeleportPlayerX = _posX, TeleportPlayerZ = _posZ
            });
        }

        private void UpdateChaseCamera(ZomberaCameraController camera, float dt, bool snapImmediate)
        {
            if (camera == null || MathF.Abs(_speedMps) < 0.15f) return;
            var target = new Vector2(_posX, _posZ);
            _chaseFocusXZ = snapImmediate ? target : _chaseFocusXZ.Lerp(target, 1f - MathF.Exp(-7.5f * Math.Clamp(dt, 0.001f, 0.25f)));
            camera.JumpTo(_chaseFocusXZ, Math.Clamp(camera.Distance, 14f, 42f));
        }

        private static float SampleGround(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, float x, float z) =>
            sampler != null ? sampler.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);
    }
}
