// GodotVehiclePhysicsController.cs — Milestone G34 4-wheel spring-damper vehicle physics,
// Ackermann steering, handbrake drift, gear/RPM curve, fuel/battery/repair (Tier-1 Zombera.Driving),
// SpotLight3D headlights & siren flashers, G27 120 kg trunk transfers, zombie ramming & G24 building crashes.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Driving;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class GodotVehiclePhysicsController
    {
        private const float WheelTrackHalfM = 0.86f, WheelBaseHalfM = 1.38f, SuspensionRestM = 0.42f;
        private const float SpringStiffness = 28f, DamperRate = 6.2f, BuildingCrashMinSpeedMps = 12f;

        private readonly PlayerVehiclePhysicsState _state = new();
        private readonly Dictionary<int, float> _victimRehitCooldown = new(32);
        private readonly List<int> _expiredVictimKeys = new(16);
        private ZomberaMain _host;
        private Node3D _rigRoot;
        private SpotLight3D _leftHeadlight, _rightHeadlight;
        private MeshInstance3D _sirenRedMesh, _sirenBlueMesh;
        private MeshInstance3D[] _wheels;
        private const float WheelVizRadius = 0.34f;
        private float _stepAccum, _sirenClock, _buildingCrashCooldown;
        private bool _playerDriving;
        private int _drivingSkillLevel = 20;

        public PlayerVehiclePhysicsState State => _state;
        public bool IsPlayerDriving => _playerDriving;
        public string TrunkContainerId => _state.Trunk.TrunkContainerId;

        public void Initialize(ZomberaMain host, Node3D parent)
        {
            _host = host;
            _state.Tuning = VehicleTuning.Sedan();
            _state.DrivingRules = new DrivingTuning();
            _state.Kinematics = new VehicleState { Health = _state.Tuning.MaxHealth };
            _state.Wheels[0].LocalOffset = new Vector3(-WheelTrackHalfM, 0f, WheelBaseHalfM);
            _state.Wheels[1].LocalOffset = new Vector3(WheelTrackHalfM, 0f, WheelBaseHalfM);
            _state.Wheels[2].LocalOffset = new Vector3(-WheelTrackHalfM, 0f, -WheelBaseHalfM);
            _state.Wheels[3].LocalOffset = new Vector3(WheelTrackHalfM, 0f, -WheelBaseHalfM);
            if (host?.WorldLoot?.Catalog != null) _state.Trunk.AttachInventoryCatalog(host.WorldLoot.Catalog);
            _state.Trunk.TryStore("kit_repair", "Vehicle Repair Kit", 1, 2.5f);
            _state.Trunk.TryStore("jerrycan_fuel", "Fuel Jerrycan", 1, 6.0f);
            if (host != null)
            {
                _state.Kinematics.X = host.CityCenter.X; _state.Kinematics.Z = host.CityCenter.Y;
                _state.WorldY = host.WorldScene?.Terrain?.Sample(_state.Kinematics.X, _state.Kinematics.Z) ?? 0f;
            }
            if (parent != null) BuildVehicleLightingRig(parent);
        }

        public bool HandleInput(InputEvent @event, bool isPlaying)
        {
            if (!isPlaying || !_playerDriving || @event is not InputEventKey key || !key.Pressed || key.Echo) return false;
            if (key.Keycode == Key.L) { ToggleHeadlights(); return true; }
            if (key.Keycode == Key.Y) { ToggleSiren(); return true; }
            return false;
        }

        public bool ToggleHeadlights() { _state.HeadlightsOn = !_state.HeadlightsOn; PlayAudio("ui_click"); return _state.HeadlightsOn; }
        public bool ToggleSiren() { _state.SirenOn = !_state.SirenOn; PlayAudio("ui_click"); return _state.SirenOn; }
        public void SetDrivingSkillLevel(int level) => _drivingSkillLevel = Math.Clamp(level, 0, 100);

        public void Update(float dt, bool isPlaying, bool isPaused)
        {
            if (dt <= 0f || isPaused) return;
            var frame = _host?.LastFrame;
            var driveCtrl = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            var inVehicle = driveCtrl != null && driveCtrl.IsActive && !driveCtrl.IsHorse;

            if (inVehicle && !_playerDriving)
            {
                _state.Kinematics.X = driveCtrl.Position.X;
                _state.Kinematics.Z = driveCtrl.Position.Z;
                _state.Kinematics.Yaw = driveCtrl.YawRad;
            }
            _playerDriving = inVehicle;
            if (!_playerDriving) { UpdateLightsVisual(dt, isNight: false, active: false); return; }

            var input = isPlaying ? ReadLiveInput() : default;
            var hour = frame?.SimHours ?? 10.5f;
            var isNight = hour < 6.0f || hour >= 19.2f;
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            StepPhysics(in input, Math.Clamp(dt, 0.001f, 0.1f), _host?.WorldScene?.Terrain, surface, frame, isNight);
        }

        public void StepPhysics(
            in VehicleInput rawInput, float dt, WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler surface, GameSimFrame frame, bool isNight)
        {
            if (dt <= 0f) return;
            TickCooldowns(dt);

            var fx = DrivingSkillEffects.From(_drivingSkillLevel, _state.DrivingRules);
            var effectiveInput = BuildEffectiveInput(in rawInput);
            var effectiveTuning = BuildEffectiveTuning();
            _state.HandbrakeActive = effectiveInput.Handbrake;
            _state.BrakeLightsOn = effectiveInput.Handbrake || (effectiveInput.Throttle < -0.05f && _state.Kinematics.ForwardSpeed > 0.4f);
            _state.TaillightsOn = _state.HeadlightsOn || _state.BrakeLightsOn;

            var prevSpeed = _state.Kinematics.ForwardSpeed;
            VehicleKinematics.Advance(ref _state.Kinematics, in effectiveInput, effectiveTuning, in fx, dt, ref _stepAccum);
            var longAccel = dt > 0.0001f ? (_state.Kinematics.ForwardSpeed - prevSpeed) / dt : 0f;

            UpdateAckermannAndWheels(dt, terrain, surface, longAccel);
            UpdateGearAndRpm();
            UpdateFuelAndBattery(in effectiveInput, dt);
            CheckZombieRamming(frame, in fx);
            CheckBuildingCollision();
            UpdateLightsVisual(dt, isNight, active: true);
        }

        public bool RepairEngine(int mechanicsLevel = 25, bool hasRepairKit = true)
        {
            var m = _state.Maintenance;
            var minHp = MathF.Min(m.EngineHealth, MathF.Min(m.BumperHealth, MathF.Min(m.TireHealth, _state.Kinematics.Health)));
            if (CarRepairRules.Decide(minHp, _state.Tuning.MaxHealth, hasRepairKit) != CarRepairDecision.Allowed) return false;

            var outcome = CarRepairRules.Resolve(mechanicsLevel, minHp, _state.Tuning.MaxHealth, _state.DrivingRules);
            var add = MathF.Max(outcome.Restored, 20f);
            m.EngineHealth = MathF.Min(100f, m.EngineHealth + add);
            m.BumperHealth = MathF.Min(100f, m.BumperHealth + add);
            m.TireHealth = MathF.Min(100f, m.TireHealth + add);
            _state.Kinematics.Health = MathF.Min(_state.Tuning.MaxHealth, _state.Kinematics.Health + outcome.Restored);
            PlayAudio("ui_click");
            return true;
        }

        public float Refuel(float liters) { if (liters > 0f) _state.Maintenance.Fuel = Math.Clamp(_state.Maintenance.Fuel + liters, 0f, 100f); return _state.Maintenance.Fuel; }
        public float SwapBattery(float chargePct = 100f) { _state.Maintenance.Battery = Math.Clamp(chargePct, 0f, 100f); return _state.Maintenance.Battery; }
        public bool StoreInTrunk(string itemId, string displayName, int qty, float unitWeightKg) => _state.Trunk.TryStore(itemId, displayName, qty, unitWeightKg);

        public bool TransferTrunkItemToPlayer(string itemId, int qty, GameSimWorldHost simHost = null)
        {
            if (!_state.Trunk.TryRemove(itemId, qty, out var taken)) return false;
            simHost?.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "inventory.give",
                Args = new Dictionary<string, JsonElement>
                {
                    ["itemId"] = JsonSerializer.SerializeToElement(taken.ItemId),
                    ["qty"] = JsonSerializer.SerializeToElement(taken.Quantity)
                }
            });
            return true;
        }

        public VictimHitOutcome EvaluateZombieRamming(float impactSpeedMps, int zombieCount = 1)
        {
            var fx = DrivingSkillEffects.From(_drivingSkillLevel, _state.DrivingRules);
            var outcome = CrashRules.ResolveVictim(MathF.Abs(impactSpeedMps), in fx, _state.DrivingRules);
            if (!outcome.Knockdown || zombieCount <= 0) return outcome;
            var hits = Math.Min(zombieCount, 6);
            _state.RammedZombiesCount += hits;
            _state.Maintenance.BumperHealth = MathF.Max(0f, _state.Maintenance.BumperHealth - outcome.CarDamage * hits);
            _state.Kinematics.Health = MathF.Max(0f, _state.Kinematics.Health - outcome.CarDamage * hits);
            _state.Kinematics.ForwardSpeed *= MathF.Pow(outcome.SpeedRetention, hits);
            return outcome;
        }

        public bool TryTriggerBuildingImpact(Vector3 hitPos, float impactSpeedMps, Vector2 wallNormalXZ, GodotDestructibleBuildingSystem destructibles)
        {
            if (impactSpeedMps <= BuildingCrashMinSpeedMps) return false;
            var fx = DrivingSkillEffects.From(_drivingSkillLevel, _state.DrivingRules);
            var crash = CrashRules.Resolve(impactSpeedMps, in fx, _state.DrivingRules);
            VehicleKinematics.ApplyImpact(ref _state.Kinematics, wallNormalXZ.X, wallNormalXZ.Y, _state.DrivingRules.ImpactRestitution);
            _state.Maintenance.BumperHealth = MathF.Max(0f, _state.Maintenance.BumperHealth - crash.CarDamage);
            _state.Maintenance.EngineHealth = MathF.Max(0f, _state.Maintenance.EngineHealth - crash.CarDamage * 0.65f);
            _state.Kinematics.Health = MathF.Max(0f, _state.Kinematics.Health - crash.CarDamage);
            _state.BuildingImpactCount++;
            destructibles?.DamageBuildingAtPoint(hitPos, MathF.Max(45f, impactSpeedMps * 8.5f), BuildingDamageSource.VehicleRam);
            return true;
        }

        public (bool Ok, int Wheels, float SpeedMps, bool DriftOk, bool RepairFuelOk, bool TrunkOk, bool RammingOk) RunSelfTest(WorldTerrainSampler terrain)
        {
            var savedKin = _state.Kinematics; var m = _state.Maintenance;
            var savedStats = (m.Fuel, m.Battery, m.EngineHealth, m.BumperHealth);
            _state.Kinematics = new VehicleState { X = _host?.CityCenter.X ?? 0f, Z = _host?.CityCenter.Y ?? 0f, Health = 100f };
            m.Fuel = 60f; m.Battery = 55f; m.EngineHealth = 100f; m.BumperHealth = 100f; _stepAccum = 0f;

            var accelInput = new VehicleInput { Throttle = 1f, Steer = 0.25f };
            for (var i = 0; i < 45; i++) StepPhysics(in accelInput, 0.05f, terrain, null, null, isNight: true);
            var peakSpeed = _state.Kinematics.Speed; var wheelsGrounded = CountGroundedWheels();

            var driftInput = new VehicleInput { Throttle = 0.6f, Steer = 1f, Handbrake = true };
            float maxSlip = 0f, maxLat = 0f;
            for (var i = 0; i < 20; i++)
            {
                StepPhysics(in driftInput, 0.05f, terrain, null, null, isNight: true);
                maxSlip = MathF.Max(maxSlip, MathF.Max(_state.Wheels[2].SlipRatio, _state.Wheels[3].SlipRatio));
                maxLat = MathF.Max(maxLat, MathF.Abs(_state.Kinematics.LateralSpeed));
            }
            var driftOk = maxSlip >= 0.45f && maxLat > 0.2f;
            var fuelBurned = m.Fuel < 60f;
            var refueled = Refuel(30f) > 75f; var swappedBat = SwapBattery(100f) >= 99.9f;
            m.EngineHealth = 52f; _state.Kinematics.Health = 52f;
            var repairFuelOk = fuelBurned && refueled && swappedBat && RepairEngine(35, true) && m.EngineHealth > 75f;
            var trunkOk = StoreInTrunk("ammo_9mm_crate", "9mm Ammo Crate", 2, 10f) && !StoreInTrunk("generator_heavy", "Heavy Generator", 1, 150f)
                && TransferTrunkItemToPlayer("ammo_9mm_crate", 2) && _state.Trunk.CapacityKg >= 120f;
            var ram = EvaluateZombieRamming(16f, zombieCount: 2);
            var crashOk = TryTriggerBuildingImpact(new Vector3(_state.Kinematics.X, _state.WorldY + 1f, _state.Kinematics.Z), 15f, new Vector2(0f, -1f), null);
            var rammingOk = ram.Killed && ram.Knockdown && m.BumperHealth < 100f && crashOk;

            _state.Kinematics = savedKin; (m.Fuel, m.Battery, m.EngineHealth, m.BumperHealth) = savedStats;
            return (wheelsGrounded == 4 && peakSpeed > 8f && driftOk && repairFuelOk && trunkOk && rammingOk,
                wheelsGrounded, peakSpeed, driftOk, repairFuelOk, trunkOk, rammingOk);
        }

        public void Dispose() { if (_rigRoot != null && GodotObject.IsInstanceValid(_rigRoot)) _rigRoot.QueueFree(); _rigRoot = null; }

        private void BuildVehicleLightingRig(Node3D parent)
        {
            _rigRoot = new Node3D { Name = "VehiclePhysicsG34", Visible = false };
            parent.AddChild(_rigRoot);
            _leftHeadlight = CreateHeadlight("HeadlightL", new Vector3(-0.62f, 0.82f, 1.95f));
            _rightHeadlight = CreateHeadlight("HeadlightR", new Vector3(0.62f, 0.82f, 1.95f));
            _rigRoot.AddChild(_leftHeadlight); _rigRoot.AddChild(_rightHeadlight);
            var box = new BoxMesh { Size = new Vector3(0.32f, 0.14f, 0.22f) };
            _sirenRedMesh = CreateSirenMesh("SirenRed", box, new Color(0.95f, 0.12f, 0.14f), new Vector3(-0.34f, 1.62f, 0.12f));
            _sirenBlueMesh = CreateSirenMesh("SirenBlue", box, new Color(0.14f, 0.42f, 0.98f), new Vector3(0.34f, 1.62f, 0.12f));
            _rigRoot.AddChild(_sirenRedMesh); _rigRoot.AddChild(_sirenBlueMesh);
            var actorSys = _host?.Subsystems?.ActorSystem as GodotRealActorSystem;
            Mesh bodyMesh = null; float bodyY = 0f;
            if (actorSys != null) { bodyMesh = actorSys.GetVehicleMesh("svp_car1", out var bodyBottomY, out _); bodyY = -bodyBottomY; }
            if (bodyMesh == null) { bodyMesh = new BoxMesh { Size = new Vector3(1.82f, 1.12f, 4.1f) }; bodyY = 0.56f; }
            _rigRoot.AddChild(new MeshInstance3D { Name = "Body", Mesh = bodyMesh, Position = new Vector3(0f, bodyY, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _wheels = new MeshInstance3D[4];
            var wheelMesh = new CylinderMesh
            {
                TopRadius = WheelVizRadius, BottomRadius = WheelVizRadius, Height = 0.2f,
                RadialSegments = 10, Rings = 1,
                Material = new StandardMaterial3D { AlbedoColor = new Color(0.04f, 0.04f, 0.05f) }
            };
            for (var i = 0; i < 4; i++)
            {
                _wheels[i] = new MeshInstance3D { Name = $"Wheel{i}", Mesh = wheelMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                _rigRoot.AddChild(_wheels[i]);
            }
        }

        private static SpotLight3D CreateHeadlight(string name, Vector3 pos) => new()
        {
            Name = name, Position = pos, RotationDegrees = new Vector3(-8f, 180f, 0f),
            LightColor = new Color(1.0f, 0.94f, 0.80f), LightEnergy = 3.2f,
            SpotRange = 36f, SpotAngle = 32f, ShadowEnabled = false, Visible = false
        };

        private static MeshInstance3D CreateSirenMesh(string name, BoxMesh box, Color col, Vector3 pos) => new()
        {
            Name = name, Mesh = box, Position = pos, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = col, EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = 3.5f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }
        };

        private VehicleInput BuildEffectiveInput(in VehicleInput raw) =>
            _state.Maintenance.CanRunEngine ? raw : new VehicleInput { Throttle = 0f, Steer = raw.Steer, Handbrake = raw.Handbrake || MathF.Abs(raw.Throttle) > 0.1f };

        private VehicleTuning BuildEffectiveTuning()
        {
            var t = _state.Tuning; var m = _state.Maintenance;
            return new VehicleTuning
            {
                MaxForwardSpeed = t.MaxForwardSpeed * m.EffectiveTopSpeedFactor, MaxReverseSpeed = t.MaxReverseSpeed,
                Acceleration = t.Acceleration * m.EffectiveTopSpeedFactor, ReverseAcceleration = t.ReverseAcceleration,
                BrakeDeceleration = t.BrakeDeceleration, RollingDeceleration = t.RollingDeceleration, AeroDrag = t.AeroDrag,
                MaxSteerDegrees = t.MaxSteerDegrees, HighSpeedSteerFactor = t.HighSpeedSteerFactor,
                SteerRateDegrees = t.SteerRateDegrees, SteerReturnRateDegrees = t.SteerReturnRateDegrees, Wheelbase = t.Wheelbase,
                LateralGrip = t.LateralGrip * m.EffectiveGripFactor, HandbrakeGrip = t.HandbrakeGrip * m.EffectiveGripFactor,
                HandbrakeDeceleration = t.HandbrakeDeceleration, MaxLateralAcceleration = t.MaxLateralAcceleration * m.EffectiveGripFactor,
                MaxHealth = t.MaxHealth
            };
        }

        private void UpdateAckermannAndWheels(float dt, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float longAccel)
        {
            var sin = _state.Kinematics.HeadingX; var cos = _state.Kinematics.HeadingZ;
            ComputeAckermannAngles(_state.Kinematics.SteerAngle, out var steerL, out var steerR);
            var rearSlip = _state.HandbrakeActive
                ? Math.Clamp(0.55f + MathF.Abs(_state.Kinematics.LateralSpeed) * 0.12f, 0.55f, 1f)
                : Math.Clamp(MathF.Abs(_state.Kinematics.LateralSpeed) * 0.08f, 0f, 0.45f);
            var spinDelta = (_state.Kinematics.ForwardSpeed / 0.36f) * dt;

            var sumY = 0f;
            for (var i = 0; i < 4; i++)
            {
                ref var w = ref _state.Wheels[i];
                var wx = _state.Kinematics.X + cos * w.LocalOffset.X + sin * w.LocalOffset.Z;
                var wz = _state.Kinematics.Z - sin * w.LocalOffset.X + cos * w.LocalOffset.Z;
                var gy = SampleGround(terrain, surface, wx, wz);

                w.GroundY = gy; w.IsGrounded = true; w.PreviousCompression = w.Compression;
                var targetComp = Math.Clamp(0.5f + (gy - _state.WorldY) / SuspensionRestM, 0.05f, 0.98f);
                w.Compression = Mathf.Lerp(w.Compression, targetComp, Math.Clamp(dt * 12f, 0.1f, 1f));
                var compVel = dt > 0.0001f ? (w.Compression - w.PreviousCompression) / dt : 0f;
                w.SpringForce = MathF.Max(0f, w.Compression * SpringStiffness + compVel * DamperRate);
                w.SteerAngleRad = i == 0 ? steerL : (i == 1 ? steerR : 0f);
                w.SlipRatio = i >= 2 ? rearSlip : Math.Clamp(MathF.Abs(_state.Kinematics.SteerAngle) * 0.25f, 0f, 0.35f);
                w.SpinAngleRad = (w.SpinAngleRad + spinDelta) % (MathF.PI * 2f);
                sumY += gy;
            }

            _state.WorldY = sumY * 0.25f;
            var frontY = (_state.Wheels[0].GroundY + _state.Wheels[1].GroundY) * 0.5f;
            var rearY = (_state.Wheels[2].GroundY + _state.Wheels[3].GroundY) * 0.5f;
            var leftY = (_state.Wheels[0].GroundY + _state.Wheels[2].GroundY) * 0.5f;
            var rightY = (_state.Wheels[1].GroundY + _state.Wheels[3].GroundY) * 0.5f;
            _state.PitchRad = Math.Clamp(MathF.Atan2(rearY - frontY, WheelBaseHalfM * 2f) + Math.Clamp(-longAccel * 0.008f, -0.06f, 0.06f), -0.38f, 0.38f);
            _state.RollRad = Math.Clamp(MathF.Atan2(leftY - rightY, WheelTrackHalfM * 2f) + Math.Clamp(_state.Kinematics.LateralSpeed * 0.015f, -0.08f, 0.08f), -0.32f, 0.32f);
            _state.SuspensionHeaveM = (_state.Wheels[0].Compression + _state.Wheels[1].Compression + _state.Wheels[2].Compression + _state.Wheels[3].Compression) * 0.25f * SuspensionRestM;
        }

        private static void ComputeAckermannAngles(float centerSteerRad, out float leftRad, out float rightRad)
        {
            if (MathF.Abs(centerSteerRad) < 0.001f) { leftRad = 0f; rightRad = 0f; return; }
            var l = WheelBaseHalfM * 2f; var w = WheelTrackHalfM * 2f;
            var r = l / MathF.Tan(MathF.Abs(centerSteerRad));
            var inner = MathF.Atan(l / MathF.Max(0.4f, r - w * 0.5f));
            var outer = MathF.Atan(l / (r + w * 0.5f));
            if (centerSteerRad > 0f) { rightRad = inner; leftRad = outer; } else { leftRad = -inner; rightRad = -outer; }
        }

        private void UpdateGearAndRpm()
        {
            var spd = _state.Kinematics.ForwardSpeed;
            if (spd < -0.35f) { _state.CurrentGear = -1; _state.EngineRpm = 1100f + MathF.Min(1f, MathF.Abs(spd) / 6f) * 3200f; return; }
            if (spd < 0.25f) { _state.CurrentGear = 0; _state.EngineRpm = 850f; return; }
            var ratio = Math.Clamp(spd / MathF.Max(1f, _state.Tuning.MaxForwardSpeed), 0f, 1f);
            _state.CurrentGear = Math.Clamp(1 + (int)(ratio * 4.99f), 1, 5);
            _state.EngineRpm = Math.Clamp(1300f + ((ratio * 5f) - (_state.CurrentGear - 1)) * 4600f, 950f, 6800f);
        }

        private void UpdateFuelAndBattery(in VehicleInput input, float dt)
        {
            var m = _state.Maintenance;
            if (m.CanRunEngine)
            {
                m.Fuel = MathF.Max(0f, m.Fuel - (0.06f + MathF.Abs(input.Throttle) * 0.28f + (_state.EngineRpm / 6800f) * 0.14f) * dt);
                m.Battery = MathF.Min(100f, m.Battery + 0.08f * dt);
                return;
            }
            var elecDrain = (_state.HeadlightsOn ? 0.04f : 0f) + (_state.SirenOn ? 0.06f : 0f);
            if (elecDrain > 0f) m.Battery = MathF.Max(0f, m.Battery - elecDrain * dt);
        }

        private void CheckZombieRamming(GameSimFrame frame, in DrivingSkillEffects fx)
        {
            var speed = MathF.Abs(_state.Kinematics.ForwardSpeed);
            if (frame?.Zombies == null || speed < _state.DrivingRules.VictimMinSpeed) return;
            for (var i = 0; i < frame.Zombies.Count; i++)
            {
                var z = frame.Zombies[i];
                if (_victimRehitCooldown.ContainsKey(z.Id)) continue;
                var dx = z.X - _state.Kinematics.X; var dz = z.Z - _state.Kinematics.Z;
                if (dx * dx + dz * dz > 5.8f) continue;

                var outcome = CrashRules.ResolveVictim(speed, in fx, _state.DrivingRules);
                _victimRehitCooldown[z.Id] = _state.DrivingRules.VictimRehitSeconds;
                if (!outcome.Knockdown) continue;
                _state.RammedZombiesCount++;
                _state.Maintenance.BumperHealth = MathF.Max(0f, _state.Maintenance.BumperHealth - outcome.CarDamage);
                _state.Kinematics.Health = MathF.Max(0f, _state.Kinematics.Health - outcome.CarDamage);
                _state.Kinematics.ForwardSpeed *= outcome.SpeedRetention;
                PlayAudio("hit_heavy");
            }
        }

        private void CheckBuildingCollision()
        {
            var speed = _state.Kinematics.Speed;
            if (_buildingCrashCooldown > 0f || speed <= BuildingCrashMinSpeedMps) return;
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null) return;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                var dx = _state.Kinematics.X - b.X; var dz = _state.Kinematics.Z - b.Z;
                var rad = MathF.Max(b.Width, b.Depth) * 0.5f + 1.4f;
                if (dx * dx + dz * dz > rad * rad) continue;
                _buildingCrashCooldown = 0.75f;
                TryTriggerBuildingImpact(new Vector3(_state.Kinematics.X, _state.WorldY + 1.1f, _state.Kinematics.Z), speed, new Vector2(dx, dz), _host.DestructibleBuildings);
                PlayAudio("explosion");
                break;
            }
        }

        private void UpdateLightsVisual(float dt, bool isNight, bool active)
        {
            if (_rigRoot == null || !GodotObject.IsInstanceValid(_rigRoot)) return;
            _rigRoot.Visible = active;
            if (!active) return;
            _rigRoot.Position = new Vector3(_state.Kinematics.X, _state.WorldY, _state.Kinematics.Z);
            _rigRoot.Rotation = new Vector3(_state.PitchRad, _state.Kinematics.Yaw, _state.RollRad);
            if (_wheels != null)
                for (var i = 0; i < 4; i++)
                {
                    var o = _state.Wheels[i].LocalOffset;
                    var th = _state.Wheels[i].SpinAngleRad;
                    var cth = MathF.Cos(th); var sth = MathF.Sin(th);
                    var wb = new Basis(new Vector3(0f, cth, sth), new Vector3(1f, 0f, 0f), new Vector3(0f, -sth, cth));
                    _wheels[i].Transform = new Transform3D(wb, new Vector3(o.X, WheelVizRadius, o.Z));
                }
            var lightsOn = _state.HeadlightsOn && _state.Maintenance.HasElectricalPower && isNight;
            _leftHeadlight.Visible = lightsOn; _rightHeadlight.Visible = lightsOn;
            _sirenClock += dt * 7.5f;
            var sirenActive = _state.SirenOn && _state.Maintenance.HasElectricalPower;
            var phaseRed = ((int)_sirenClock & 1) == 0;
            _sirenRedMesh.Visible = sirenActive && phaseRed; _sirenBlueMesh.Visible = sirenActive && !phaseRed;
        }

        private void TickCooldowns(float dt)
        {
            if (_buildingCrashCooldown > 0f) _buildingCrashCooldown = MathF.Max(0f, _buildingCrashCooldown - dt);
            if (_victimRehitCooldown.Count == 0) return;
            _expiredVictimKeys.Clear();
            foreach (var kv in _victimRehitCooldown) if (kv.Value - dt <= 0f) _expiredVictimKeys.Add(kv.Key);
            for (var i = 0; i < _expiredVictimKeys.Count; i++) _victimRehitCooldown.Remove(_expiredVictimKeys[i]);
        }

        private int CountGroundedWheels() { var n = 0; for (var i = 0; i < 4; i++) if (_state.Wheels[i].IsGrounded) n++; return n; }

        private void PlayAudio(string cue) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlaySpatialCue(
                cue, new Vector3(_state.Kinematics.X, _state.WorldY, _state.Kinematics.Z));

        private static VehicleInput ReadLiveInput() => new()
        {
            Throttle = (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up) ? 1f : 0f) - (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down) ? 1f : 0f),
            Steer = (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right) ? 1f : 0f) - (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left) ? 1f : 0f),
            Handbrake = Input.IsKeyPressed(Key.Space)
        };

        private static float SampleGround(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float x, float z) =>
            surface != null ? surface.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);
    }
}
