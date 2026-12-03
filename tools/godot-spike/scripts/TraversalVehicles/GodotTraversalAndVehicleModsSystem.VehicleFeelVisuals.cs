// GodotTraversalAndVehicleModsSystem.VehicleFeelVisuals.cs — Zero-GC live vehicle feel adapter:
// syncs the active driven/parked vehicle with weight-transfer suspension (non-inverted hill roll),
// crisp brake/reverse/turn-signal lights & Police/Ambulance/Fire alternating red-blue lightbars,
// enter/exit A-pillar door swing cues, progressive engine damage smoke/spark tiers (<65% / <35% / <10%),
// hotwire splice sparks, and rear trunk loot highlight indicator.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on ALL SetInstanceColor, zero GC in Tick.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTraversalAndVehicleModsSystem
    {
        private const string PlayerLiveVehicleId = "veh_player_live";
        private const int SignalLightPoolCap = 64;
        private const int DoorSwingPoolCap = 16;
        private const int DamageSmokePoolCap = 64;
        private const int DamageSparkPoolCap = 32;
        private const float TrunkHighlightRangeSq = 16f * 16f;

        private struct DamageParticle
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float Age;
            public float Life;
            public float Scale0;
            public float Scale1;
            public Color ColorSrgb;
        }

        private readonly DamageParticle[] _smokePool = new DamageParticle[DamageSmokePoolCap];
        private readonly DamageParticle[] _sparkPool = new DamageParticle[DamageSparkPoolCap];
        private int _smokeCursor;
        private int _sparkCursor;
        private int _particleSeed = 17;

        private MultiMesh _signalLightMm;
        private MultiMesh _doorSwingMm;
        private MultiMesh _damageSmokeMm;
        private MultiMesh _damageSparkMm;

        private bool _wasPlayerInCar;
        private bool _hasPrevPlayerMotion;
        private float _playerInCarSec;
        private float _prevPlayerSpeedMps;
        private float _prevPlayerYawRad;
        private Vector3 _prevPlayerVehPos;

        private static readonly Color ColDoorMetal = new(0.26f, 0.29f, 0.33f);
        private static readonly Color ColDoorTrim = new(0.82f, 0.84f, 0.88f);

        private void InitializeVehicleFeelVisuals()
        {
            if (_root == null) return;
            _signalLightMm = BuildFeelBoxPool("VehicleSignalAndEmergencyLights", SignalLightPoolCap, 0.1f, 0f, unshaded: true, additive: false);
            _doorSwingMm = BuildFeelBoxPool("VehicleSwingingDoors", DoorSwingPoolCap, 0.45f, 0.45f, unshaded: false, additive: false);
            _damageSmokeMm = BuildFeelSmokePool("VehicleDamageSmoke", DamageSmokePoolCap);
            _damageSparkMm = BuildFeelBoxPool("VehicleDamageSparks", DamageSparkPoolCap, 0.1f, 0f, unshaded: true, additive: true);
        }

        private void DisposeVehicleFeelVisuals()
        {
            _tireTracks = null;
            _tireSession = false;
            _signalLightMm = null;
            _doorSwingMm = null;
            _damageSmokeMm = null;
            _damageSparkMm = null;
            _wasPlayerInCar = false;
            _hasPrevPlayerMotion = false;
            _playerInCarSec = 0f;
            Array.Clear(_smokePool, 0, _smokePool.Length);
            Array.Clear(_sparkPool, 0, _sparkPool.Length);
        }

        private MultiMesh BuildFeelBoxPool(string name, int cap, float rough, float metallic, bool unshaded, bool additive)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = cap,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = rough, Metallic = metallic };
            if (unshaded) mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            if (additive)
            {
                mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                mat.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
                mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
            }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private MultiMesh BuildFeelSmokePool(string name, int cap)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = cap,
                VisibleInstanceCount = 0,
                Mesh = new SphereMesh { Radius = 0.42f, Height = 0.80f, RadialSegments = 8, Rings = 4 }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 1f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
            };
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private void TickVehicleFeelAndVisuals(float dt, Vector3 actorPos)
        {
            TickTireContacts(dt);
            SyncLivePlayerVehicleState(dt);
            StepAllVehiclesFeel(dt);
            if (_signalLightMm == null) return;

            bool showTrunkHint = _host != null && !_host.IsQaHudHidden && _host.IsHudVisible;
            int lightIdx = 0, doorIdx = 0;
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                var basis = VehicleSuspensionSolver.BuildUprightBasis(v.YawRad, v.Suspension.TotalPitchRad, v.Suspension.TotalRollRad);
                var origin = v.Position + new Vector3(0f, v.Suspension.DynamicHeaveM, 0f);
                EmitVehicleLightsAndTrunk(v, origin, basis, actorPos, showTrunkHint, ref lightIdx);
                EmitSwingingDoorVisuals(v, origin, basis, ref doorIdx);
                EmitVehicleDamageParticles(v, origin, basis, dt);
            }

            _signalLightMm.VisibleInstanceCount = lightIdx;
            if (_doorSwingMm != null) _doorSwingMm.VisibleInstanceCount = doorIdx;
            StepAndUploadParticles(dt);
        }

        private void SyncLivePlayerVehicleState(float dt)
        {
            var drive = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            if (drive == null) return;

            bool inCar = drive.IsActive && !drive.IsHorse;
            if (!inCar && !drive.HasRegisteredVehicle) { _wasPlayerInCar = false; _hasPrevPlayerMotion = false; _playerInCarSec = 0f; return; }

            var v = EnsurePlayerLiveVehicle(drive);
            HandlePlayerDoorEnterExit(v, drive, inCar, dt);

            var vehPos = inCar ? drive.Position : drive.RegisteredVehiclePos;
            var vehYaw = inCar ? drive.YawRad : drive.RegisteredVehicleYawRad;
            var vehSpeed = inCar ? drive.SpeedMps : 0f;
            ComputeLivePlayerAccel(inCar, vehPos, vehYaw, vehSpeed, dt, out float longAccel, out float latAccel, out float steerEst);

            v.Position = vehPos;
            v.YawRad = vehYaw;
            v.SpeedMps = vehSpeed;
            v.SteerInput = steerEst;
            v.IsBraking = inCar && drive.IsBraking;
            v.HeadlightsOn = drive.HeadlightsOn;
            SyncPlayerPhysicsAndTrunk(v);

            SampleVehicleGroundAndStepSuspension(v, longAccel, latAccel, dt);
            if (v.InstalledArmor != VehicleArmorSlot.None) _armorDirty = true;
        }

        private VehicleHotwireState EnsurePlayerLiveVehicle(GodotMountedDrivingController drive)
        {
            if (_vehicles.TryGetValue(PlayerLiveVehicleId, out var existing)) return existing;
            return RegisterVehicle(PlayerLiveVehicleId, drive.RegisteredVehiclePos, isLocked: false, hasKey: true, yawRad: drive.RegisteredVehicleYawRad);
        }

        private void HandlePlayerDoorEnterExit(VehicleHotwireState v, GodotMountedDrivingController drive, bool inCar, float dt)
        {
            bool entered = inCar && !_wasPlayerInCar;
            bool exited = (!inCar && _wasPlayerInCar) || drive.JustExitedVehicle;
            _wasPlayerInCar = inCar;

            if (inCar) _playerInCarSec = entered ? 0f : _playerInCarSec + MathF.Max(0f, dt);
            else _playerInCarSec = 0f;

            if (exited)
            {
                VehicleDoorSwingSolver.TriggerEnterExitCue(ref v.Doors, driverSide: true, holdSec: 0.35f);
                if ((v.InstalledArmor & VehicleArmorSlot.DoorPlates) != 0) _armorDirty = true;
                return;
            }

            bool shouldLatchClosed = inCar && (MathF.Abs(drive.SpeedMps) > 0.25f || _playerInCarSec > 0.25f);
            if (shouldLatchClosed)
            {
                if (LatchDoorsClosed(v) && (v.InstalledArmor & VehicleArmorSlot.DoorPlates) != 0) _armorDirty = true;
                return;
            }

            if (entered)
            {
                VehicleDoorSwingSolver.TriggerEnterExitCue(ref v.Doors, driverSide: true, holdSec: 0.15f);
                if ((v.InstalledArmor & VehicleArmorSlot.DoorPlates) != 0) _armorDirty = true;
            }
        }

        internal static bool LatchDoorsClosed(VehicleHotwireState v)
        {
            bool changed = v.Doors.AnyDoorMoving || v.Doors.DriverAngleRad > 0f || v.Doors.PassengerAngleRad > 0f;
            VehicleDoorSwingSolver.SetDoorOpen(ref v.Doors, driverSide: true, open: false);
            VehicleDoorSwingSolver.SetDoorOpen(ref v.Doors, driverSide: false, open: false);
            v.Doors.DriverAngleRad = 0f;
            v.Doors.DriverVelRad = 0f;
            v.Doors.PassengerAngleRad = 0f;
            v.Doors.PassengerVelRad = 0f;
            return changed;
        }

        private void ComputeLivePlayerAccel(
            bool inCar, Vector3 vehPos, float vehYaw, float vehSpeed, float dt,
            out float longAccel, out float latAccel, out float steerEst)
        {
            longAccel = 0f; latAccel = 0f; steerEst = 0f;
            if (inCar && _hasPrevPlayerMotion && dt > 0.0005f && vehPos.DistanceSquaredTo(_prevPlayerVehPos) < 25f)
            {
                longAccel = Math.Clamp((vehSpeed - _prevPlayerSpeedMps) / dt, -14f, 14f);
                float yawRate = Math.Clamp(Mathf.AngleDifference(_prevPlayerYawRad, vehYaw) / dt, -3.0f, 3.0f);
                latAccel = Math.Clamp(vehSpeed * yawRate, -12f, 12f);
                steerEst = Math.Clamp(yawRate * 0.65f, -1f, 1f);
            }
            _prevPlayerVehPos = vehPos;
            _prevPlayerSpeedMps = vehSpeed;
            _prevPlayerYawRad = vehYaw;
            _hasPrevPlayerMotion = inCar;
        }

        private void SyncPlayerPhysicsAndTrunk(VehicleHotwireState v)
        {
            var phys = _host?.VehiclePhysics?.State;
            if (phys == null) return;
            v.EngineHealthPct = Math.Clamp(phys.Maintenance.EngineHealth, 0f, 100f);
            v.HasTrunkLoot = phys.Trunk.Items.Count > 0;
            v.SirenOn = phys.SirenOn;
            if (phys.SirenOn && v.EmergencyKind == EmergencyServiceKind.None)
                v.EmergencyKind = EmergencyServiceKind.Police;
        }

        private void StepAllVehiclesFeel(float dt)
        {
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                if (!string.Equals(v.VehicleId, PlayerLiveVehicleId, StringComparison.Ordinal))
                    SampleVehicleGroundAndStepSuspension(v, 0f, 0f, dt);

                bool hazard = v.AlarmTriggered || v.EngineHealthPct < EngineDamageFxEvaluator.FlameSparksThresholdPct;
                bool liveSiren = v.SirenOn || (v.EmergencyKind != EmergencyServiceKind.None && _host?.ExtendedVehicles?.SirenOn == true);
                VehicleLightingSolver.Evaluate(
                    ref v.Lights, v.SpeedMps, 0f, v.IsBraking, false, v.SteerInput,
                    v.HeadlightsOn, hazard, v.EmergencyKind, liveSiren, _simClockSec);

                bool wasMoving = v.Doors.AnyDoorMoving;
                VehicleDoorSwingSolver.Step(ref v.Doors, dt);
                if ((wasMoving || v.Doors.AnyDoorMoving) && (v.InstalledArmor & VehicleArmorSlot.DoorPlates) != 0)
                    _armorDirty = true;
            }
        }

        private void SampleVehicleGroundAndStepSuspension(VehicleHotwireState v, float longAccel, float latAccel, float dt)
        {
            const float halfLen = 1.55f, halfWid = 0.88f;
            float fx = MathF.Sin(v.YawRad), fz = MathF.Cos(v.YawRad);
            float lx = fz, lz = -fx;
            float yf = SampleWalkableGroundY(v.Position.X + fx * halfLen, v.Position.Z + fz * halfLen);
            float yr = SampleWalkableGroundY(v.Position.X - fx * halfLen, v.Position.Z - fz * halfLen);
            float yl = SampleWalkableGroundY(v.Position.X + lx * halfWid, v.Position.Z + lz * halfWid);
            float yri = SampleWalkableGroundY(v.Position.X - lx * halfWid, v.Position.Z - lz * halfWid);
            VehicleSuspensionSolver.Step(ref v.Suspension, yf, yr, yl, yri, halfLen * 2f, halfWid * 2f, longAccel, latAccel, dt);
        }

        private void EmitVehicleLightsAndTrunk(
            VehicleHotwireState v, Vector3 origin, Basis basis, Vector3 actorPos, bool showTrunkHint, ref int idx)
        {
            var l = v.Lights;
            if (l.TailLightsOn)
            {
                var col = l.BrakeLightsOn ? VehicleLightingSolver.SrgbBrakeBright : VehicleLightingSolver.SrgbTailDim;
                var sz = l.BrakeLightsOn ? new Vector3(0.30f, 0.14f, 0.08f) : new Vector3(0.24f, 0.10f, 0.06f);
                EmitSignalPod(origin, basis, new Vector3(0.68f, 0.72f, -2.06f), sz, col, ref idx);
                EmitSignalPod(origin, basis, new Vector3(-0.68f, 0.72f, -2.06f), sz, col, ref idx);
                if (l.BrakeLightsOn)
                    EmitSignalPod(origin, basis, new Vector3(0f, 1.24f, -1.72f), new Vector3(0.46f, 0.07f, 0.06f), col, ref idx);
            }
            if (l.ReverseLightsOn)
            {
                var revSz = new Vector3(0.20f, 0.10f, 0.07f);
                EmitSignalPod(origin, basis, new Vector3(0.42f, 0.72f, -2.07f), revSz, VehicleLightingSolver.SrgbReverseWhite, ref idx);
                EmitSignalPod(origin, basis, new Vector3(-0.42f, 0.72f, -2.07f), revSz, VehicleLightingSolver.SrgbReverseWhite, ref idx);
            }
            if (l.LeftBlinkerLit)
            {
                EmitSignalPod(origin, basis, new Vector3(0.84f, 0.68f, 2.04f), new Vector3(0.16f, 0.10f, 0.08f), VehicleLightingSolver.SrgbBlinkerAmber, ref idx);
                EmitSignalPod(origin, basis, new Vector3(0.84f, 0.72f, -2.05f), new Vector3(0.16f, 0.10f, 0.08f), VehicleLightingSolver.SrgbBlinkerAmber, ref idx);
            }
            if (l.RightBlinkerLit)
            {
                EmitSignalPod(origin, basis, new Vector3(-0.84f, 0.68f, 2.04f), new Vector3(0.16f, 0.10f, 0.08f), VehicleLightingSolver.SrgbBlinkerAmber, ref idx);
                EmitSignalPod(origin, basis, new Vector3(-0.84f, 0.72f, -2.05f), new Vector3(0.16f, 0.10f, 0.08f), VehicleLightingSolver.SrgbBlinkerAmber, ref idx);
            }
            if (l.EmergencyRedLit)
                EmitSignalPod(origin, basis, new Vector3(0.46f, 1.62f, 0.05f), new Vector3(0.42f, 0.14f, 0.22f), VehicleLightingSolver.SrgbEmergencyRed, ref idx);
            if (l.EmergencyBlueLit)
                EmitSignalPod(origin, basis, new Vector3(-0.46f, 1.62f, 0.05f), new Vector3(0.42f, 0.14f, 0.22f), VehicleLightingSolver.SrgbEmergencyBlue, ref idx);

            if (showTrunkHint && v.HasTrunkLoot && v.Position.DistanceSquaredTo(actorPos) <= TrunkHighlightRangeSq)
            {
                float pulse = 0.72f + 0.28f * MathF.Sin(_simClockSec * 4.5f);
                var col = VehicleLightingSolver.SrgbTrunkLootGold * pulse;
                EmitSignalPod(origin, basis, new Vector3(0f, 0.94f, -2.02f), new Vector3(0.92f, 0.055f, 0.06f), col, ref idx);
                EmitSignalPod(origin, basis, new Vector3(0f, 1.24f + 0.06f * pulse, -1.96f), new Vector3(0.16f, 0.16f, 0.16f), col, ref idx);
            }
        }

        private void EmitSwingingDoorVisuals(VehicleHotwireState v, Vector3 origin, Basis basis, ref int idx)
        {
            if (_doorSwingMm == null || !v.Doors.AnyDoorMoving || MathF.Abs(v.SpeedMps) > 0.25f) return;
            if (v.Doors.DriverAngleRad > 0.01f)
                EmitSingleDoorVisual(origin, basis, true, v.Doors.DriverAngleRad, ref idx);
            if (v.Doors.PassengerAngleRad > 0.01f)
                EmitSingleDoorVisual(origin, basis, false, v.Doors.PassengerAngleRad, ref idx);
        }

        private void EmitSingleDoorVisual(Vector3 origin, Basis basis, bool driverSide, float angleRad, ref int idx)
        {
            if (idx + 2 > DoorSwingPoolCap) return;
            VehicleDoorSwingSolver.ComputeDoorPanelTransform(
                origin, basis, driverSide, angleRad,
                halfTrackX: 0.93f, doorMidY: 0.78f, frontHingeZ: 0.62f, doorLengthM: 1.04f,
                out _, out var doorBasis, out var center);
            _doorSwingMm.SetInstanceTransform(idx, new Transform3D(doorBasis * Basis.FromScale(new Vector3(0.07f, 0.64f, 1.04f)), center));
            _doorSwingMm.SetInstanceColor(idx++, ColDoorMetal.SrgbToLinear());
            _doorSwingMm.SetInstanceTransform(idx, new Transform3D(doorBasis * Basis.FromScale(new Vector3(0.085f, 0.08f, 0.98f)), center + doorBasis * new Vector3(0f, 0.30f, 0f)));
            _doorSwingMm.SetInstanceColor(idx++, ColDoorTrim.SrgbToLinear());
        }

        private void EmitVehicleDamageParticles(VehicleHotwireState v, Vector3 origin, Basis basis, float dt)
        {
            var tier = v.DamageTier;
            EmitDamageSmokePuffs(v, tier, origin, basis, dt);
            EmitDamageSparks(v, tier, origin, basis, dt);
        }

        private void EmitDamageSmokePuffs(VehicleHotwireState v, EngineDamageTier tier, Vector3 origin, Basis basis, float dt)
        {
            float smokeRate = EngineDamageFxEvaluator.SmokeEmitRateHz(tier);
            if (smokeRate <= 0f) return;

            bool isSteam = tier == EngineDamageTier.LightSteam;
            bool sputter = EngineDamageFxEvaluator.IsSputtering(v.EngineHealthPct, _simClockSec);
            float rise = (isSteam ? 1.15f : 1.85f) + (sputter ? 0.55f : 0f);
            float life = isSteam ? 1.45f : 1.95f;
            float endScale = isSteam ? 0.85f : 1.35f;
            var smokeCol = EngineDamageFxEvaluator.SmokeColorSrgb(tier);

            v.SmokeEmitAccum += dt * (sputter ? smokeRate * 1.65f : smokeRate);
            while (v.SmokeEmitAccum >= 1f)
            {
                v.SmokeEmitAccum -= 1f;
                var hoodPos = origin + basis * new Vector3(NextSigned() * 0.28f, 1.06f, 1.48f + NextSigned() * 0.16f);
                var vel = new Vector3(NextSigned() * 0.35f, rise, NextSigned() * 0.35f);
                SpawnSmoke(hoodPos, vel, life, 0.24f, endScale, smokeCol);
            }
        }

        private void EmitDamageSparks(VehicleHotwireState v, EngineDamageTier tier, Vector3 origin, Basis basis, float dt)
        {
            float sparkRate = EngineDamageFxEvaluator.SparkEmitRateHz(tier);
            if (v.Session.IsRunning) sparkRate = MathF.Max(sparkRate, 8.0f);
            if (sparkRate <= 0f) return;

            v.SparkEmitAccum += dt * sparkRate;
            while (v.SparkEmitAccum >= 1f)
            {
                v.SparkEmitAccum -= 1f;
                var localSrc = v.Session.IsRunning ? new Vector3(0.36f, 1.02f, 0.45f) : new Vector3(NextSigned() * 0.32f, 1.04f, 1.52f);
                var pos = origin + basis * localSrc;
                var vel = new Vector3(NextSigned() * 1.4f, 1.6f + MathF.Abs(NextSigned()) * 1.8f, NextSigned() * 1.4f);
                SpawnSpark(pos, vel, 0.38f, EngineDamageFxEvaluator.SparkColorSrgb(_sparkCursor));
            }
        }

        private void SpawnSmoke(Vector3 pos, Vector3 vel, float life, float s0, float s1, Color srgb)
        {
            ref var p = ref _smokePool[_smokeCursor];
            _smokeCursor = (_smokeCursor + 1) % DamageSmokePoolCap;
            p.Active = true; p.Pos = pos; p.Vel = vel; p.Age = 0f; p.Life = life; p.Scale0 = s0; p.Scale1 = s1; p.ColorSrgb = srgb;
        }

        private void SpawnSpark(Vector3 pos, Vector3 vel, float life, Color srgb)
        {
            ref var p = ref _sparkPool[_sparkCursor];
            _sparkCursor = (_sparkCursor + 1) % DamageSparkPoolCap;
            p.Active = true; p.Pos = pos; p.Vel = vel; p.Age = 0f; p.Life = life; p.Scale0 = 0.08f; p.Scale1 = 0.02f; p.ColorSrgb = srgb;
        }

        private void StepAndUploadParticles(float dt)
        {
            int smokeVis = 0;
            for (int i = 0; i < DamageSmokePoolCap; i++)
            {
                ref var p = ref _smokePool[i];
                if (!p.Active) continue;
                p.Age += dt;
                if (p.Age >= p.Life) { p.Active = false; continue; }
                p.Pos += p.Vel * dt;
                float t = p.Age / p.Life;
                float sc = Mathf.Lerp(p.Scale0, p.Scale1, t);
                var col = new Color(p.ColorSrgb.R, p.ColorSrgb.G, p.ColorSrgb.B, p.ColorSrgb.A * (1f - t));
                _damageSmokeMm.SetInstanceTransform(smokeVis, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.85f, sc)), p.Pos));
                _damageSmokeMm.SetInstanceColor(smokeVis++, col.SrgbToLinear());
            }
            if (_damageSmokeMm != null) _damageSmokeMm.VisibleInstanceCount = smokeVis;

            int sparkVis = 0;
            for (int i = 0; i < DamageSparkPoolCap; i++)
            {
                ref var p = ref _sparkPool[i];
                if (!p.Active) continue;
                p.Age += dt;
                if (p.Age >= p.Life) { p.Active = false; continue; }
                p.Vel.Y -= 5.8f * dt;
                p.Pos += p.Vel * dt;
                float t = p.Age / p.Life;
                float sc = Mathf.Lerp(p.Scale0, p.Scale1, t);
                var col = new Color(p.ColorSrgb.R, p.ColorSrgb.G, p.ColorSrgb.B, 1f - t);
                _damageSparkMm.SetInstanceTransform(sparkVis, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 2.2f, sc)), p.Pos));
                _damageSparkMm.SetInstanceColor(sparkVis++, col.SrgbToLinear());
            }
            if (_damageSparkMm != null) _damageSparkMm.VisibleInstanceCount = sparkVis;
        }

        private void EmitSignalPod(Vector3 origin, Basis basis, Vector3 localOffset, Vector3 size, Color srgb, ref int idx)
        {
            if (idx >= SignalLightPoolCap) return;
            _signalLightMm.SetInstanceTransform(idx, new Transform3D(basis * Basis.FromScale(size), origin + basis * localOffset));
            _signalLightMm.SetInstanceColor(idx++, srgb.SrgbToLinear());
        }

        private float NextSigned()
        {
            _particleSeed = unchecked(_particleSeed * 1664525 + 1013904223);
            return ((_particleSeed >> 16) & 0x3FF) / 511.5f - 1f;
        }
    }
}
