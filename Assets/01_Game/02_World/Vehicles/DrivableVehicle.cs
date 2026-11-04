// Scope: the runtime car body — drive tick, input composition, pose/wheel write, XP and probe-facing readings.
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Driving;
using Zombera.World.Traffic;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     Added to one car root the first time it is taken. Runs the Unity-free bicycle model while a driver is
    ///     seated, then resolves collision, grounds the body, writes the pose and spins the named wheel meshes.
    /// </summary>
    public sealed partial class DrivableVehicle : MonoBehaviour, ISfxEngineSource
    {
        private const float ExitSpeedLimit = 3f;
        private const float GroundingIntervalSeconds = 0.05f;
        private const float DegreesPerRadian = 57.29578f;
        private const float DefaultWheelRadius = 0.32f;
        private const float WheelRadiusMinimum = 0.05f;
        private const float MaxWheelSpinDegrees = 360f;

        private VehicleState _state;
        private VehicleState _preStepState;
        private VehicleTuning _tuning;
        private DrivingSkillEffects _effects;
        private DrivingXpMeter _xpMeter;
        private DrivingTuning _drivingTuning;
        private Unit _driver;
        private VehicleFootprint _footprint;
        private string _modelName = string.Empty;
        private float _accumulator;
        private float _lastImpactSpeed;
        private float _totalXpAwarded;
        private bool _isOwned;
        private bool _partsCached;

        private float _wheelSpinDegrees;
        private float _wheelRadius = DefaultWheelRadius;
        private Transform _wheelFrontLeft;
        private Transform _wheelFrontRight;
        private Transform _wheelRearLeft;
        private Transform _wheelRearRight;
        private Quaternion _restFrontLeft;
        private Quaternion _restFrontRight;
        private Quaternion _restRearLeft;
        private Quaternion _restRearRight;

        private Transform _seatAnchor;
        private TrafficCarGrounding.State _grounding;
        private float _groundingTimer;
        private NoiseRateGate _engineGate;
        private NoiseRateGate _hornGate;
        private NoiseRateGate _crashGate;

        public Unit Driver => _driver;
        public VehicleState State => _state;
        public VehicleFootprint Footprint => _footprint;
        public string ModelName => _modelName;
        public bool IsOwned => _isOwned;
        public bool IsDisabled => _state.Health <= 0f;
        public float Speed => _state.Speed;
        public float Health => _state.Health;
        public float MaxHealth => _tuning != null ? _tuning.MaxHealth : 0f;
        public float LastImpactSpeed => _lastImpactSpeed;
        public float TotalXpAwarded => _totalXpAwarded;
        public float YawDegrees => _state.Yaw * DegreesPerRadian;

        /// <summary>Exit is only offered below this speed; the service checks it before calling the planner.</summary>
        public static float ExitSpeedLimitMetersPerSecond => ExitSpeedLimit;

        private void Awake()
        {
            _engineGate.MinIntervalSeconds = 1f;
            _hornGate.MinIntervalSeconds = 1f;
            _crashGate.MinIntervalSeconds = 1f;
            AssignSfxSourceId();
        }

        private void Update()
        {
            var frameSeconds = Time.deltaTime;
            if (frameSeconds > 0f) TickCivilianFlings(frameSeconds);

            if (_driver == null) return;

            var manager = GameManager.Instance;
            if (manager == null || manager.CurrentState != GameState.Playing) return;

            var dt = Time.deltaTime;
            if (dt <= 0f) return;

            _preStepState = _state;
            var input = BuildInput(out var horn);
            if (_state.Health <= 0f) input.Throttle = 0f;

            VehicleKinematics.Advance(ref _state, in input, _tuning, in _effects, dt, ref _accumulator);
            ResolveCollisions();
            TickGrounding(dt);
            WritePose();

            var victimSpeed = Mathf.Abs(_state.ForwardSpeed);
            TickRunOver(victimSpeed);
            TickCivilianRunOver(victimSpeed);

            var movedX = _state.X - _preStepState.X;
            var movedZ = _state.Z - _preStepState.Z;
            var distance = Mathf.Sqrt((movedX * movedX) + (movedZ * movedZ));
            TickWheels(distance);
            TickExperience(distance);
            TickNoise(horn);
        }

        /// <summary>Puts the driver in this car: resets the step accumulator, skill effects and contact pose.</summary>
        public void Seat(Unit driver)
        {
            if (driver == null || _tuning == null || _drivingTuning == null) return;

            // Before CacheParts/SnapGrounding: a parked car's layer-7 box would otherwise be sampled as "ground"
            // by SampleGroundHeight's Physics.Raycast and the car would climb its own roof.
            DisableParkedBlocker();

            _driver = driver;
            _isOwned = true;
            _accumulator = 0f;
            _state.X = transform.position.x;
            _state.Z = transform.position.z;
            _state.Yaw = transform.eulerAngles.y * Mathf.Deg2Rad;
            _state.ForwardSpeed = 0f;
            _state.LateralSpeed = 0f;
            _state.SteerAngle = 0f;

            var stats = driver.Stats;
            var level = stats != null ? stats.GetStatLevel(UnitStatKey.Driving) : 1;
            _effects = DrivingSkillEffects.From(level, _drivingTuning);

            CacheParts();
            SnapGrounding();
            _victimCooldown.Clear();
            SfxEngineSources.Register(this);
            _engineGate.Reset();
            _hornGate.Reset();
            _crashGate.Reset();
        }

        /// <summary>
        ///     Disables the parked car's NavMesh blocker for good, before the first grounding sample. A taken car
        ///     must behave like traffic and a carjacked car, which never carry a bake blocker: the box's only job
        ///     is to remove walkable area under a parked prop. Called from <see cref="Seat" /> and from the one
        ///     creation route, so no grounding sample can see the car's own roof. Idempotent, and nothing in the
        ///     driving path re-enables it.
        /// </summary>
        internal void DisableParkedBlocker()
        {
            var colliders = GetComponentsInChildren<Collider>(true);
            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null) continue;
                if (collider.gameObject.layer != StreamingNavMeshTileService.NavMeshBlockerLayer) continue;

                collider.enabled = false;
                collider.gameObject.SetActive(false);
            }
        }

        /// <summary>Stops the car and forgets the driver; the health and XP totals stay with the owned car.</summary>
        public void ReleaseDriver()
        {
            SfxEngineSources.Unregister(this);
            _driver = null;
            _state.ForwardSpeed = 0f;
            _state.LateralSpeed = 0f;
            _state.SteerAngle = 0f;
        }

        /// <summary>Applies car-body damage from any source (crash, zombie contact); never below zero.</summary>
        public void ApplyDamage(float amount)
        {
            if (amount <= 0f) return;

            var damage = _drivingTuning != null
                ? CarArmourRules.Reduce(amount, _armourLevel, _drivingTuning)
                : amount;
            if (damage <= 0f) return;

            _state.Health = Mathf.Max(0f, _state.Health - damage);
        }

        /// <summary>Restores car-body health from a repair kit; never above the configured maximum.</summary>
        public void RepairBy(float amount)
        {
            if (amount <= 0f) return;

            var max = MaxHealth;
            if (max <= 0f) return;

            _state.Health = Mathf.Min(max, _state.Health + amount);
        }

        /// <summary>Parents the seated unit to the car's seat anchor with the footprint's local seat offset.</summary>
        public void AttachSeatedUnit(Unit unit)
        {
            if (unit == null) return;

            CacheParts();
            if (_seatAnchor == null) return;

            var unitTransform = unit.transform;
            unitTransform.SetParent(_seatAnchor, false);
            unitTransform.localPosition = new Vector3(_footprint.SeatRight, _footprint.SeatHeight, _footprint.SeatForward);
            unitTransform.localRotation = Quaternion.identity;
        }

        /// <summary>Unparents the unit back to the scene root, keeping its world pose for the exit placement.</summary>
        public void DetachSeatedUnit(Unit unit)
        {
            if (unit == null) return;

            unit.transform.SetParent(null, true);
        }

        /// <summary>Probe helper: point the stopped car along <paramref name="yawRadians" /> and re-write its pose.</summary>
        public void SetYawRadians(float yawRadians)
        {
            _state.Yaw = yawRadians;
            _state.ForwardSpeed = 0f;
            _state.LateralSpeed = 0f;
            WritePose();
        }

        private VehicleInput BuildInput(out bool horn)
        {
            var throttle = 0f;
            var steer = 0f;
            var handbrake = false;
            ReadKeyboard(ref throttle, ref steer, ref handbrake, out horn);

            if (VehicleSyntheticInput.Enabled)
            {
                throttle += VehicleSyntheticInput.Throttle;
                steer += VehicleSyntheticInput.Steer;
                handbrake |= VehicleSyntheticInput.Handbrake;
            }

            horn |= VehicleSyntheticInput.ConsumeHorn();
            return new VehicleInput
            {
                Throttle = Mathf.Clamp(throttle, -1f, 1f),
                Steer = Mathf.Clamp(steer, -1f, 1f),
                Handbrake = handbrake
            };
        }

        private static void ReadKeyboard(ref float throttle, ref float steer, ref bool handbrake, out bool horn)
        {
            horn = false;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (keyboard.wKey.isPressed) throttle += 1f;
            if (keyboard.sKey.isPressed) throttle -= 1f;
            if (keyboard.dKey.isPressed) steer += 1f;
            if (keyboard.aKey.isPressed) steer -= 1f;
            handbrake = keyboard.spaceKey.isPressed;
            horn = keyboard.hKey.wasPressedThisFrame;
        }

        private void WritePose()
        {
            var y = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var yaw = Quaternion.Euler(0f, _state.Yaw * DegreesPerRadian, 0f);
            var rotation = TrafficCarGrounding.Compose(yaw, in _grounding);
            transform.SetPositionAndRotation(new Vector3(_state.X, y, _state.Z), rotation);
        }

        private void TickWheels(float distance)
        {
            if (_wheelFrontLeft == null && _wheelRearLeft == null) return;

            var radius = _wheelRadius > WheelRadiusMinimum ? _wheelRadius : DefaultWheelRadius;
            _wheelSpinDegrees += distance / radius * DegreesPerRadian;
            if (_wheelSpinDegrees >= MaxWheelSpinDegrees) _wheelSpinDegrees -= MaxWheelSpinDegrees;

            var steerDegrees = _state.SteerAngle * DegreesPerRadian;
            ApplyWheelSpin(_wheelFrontLeft, _restFrontLeft, _wheelSpinDegrees, steerDegrees);
            ApplyWheelSpin(_wheelFrontRight, _restFrontRight, _wheelSpinDegrees, steerDegrees);
            ApplyWheelSpin(_wheelRearLeft, _restRearLeft, _wheelSpinDegrees, 0f);
            ApplyWheelSpin(_wheelRearRight, _restRearRight, _wheelSpinDegrees, 0f);
        }

        private static void ApplyWheelSpin(Transform wheel, Quaternion rest, float spin, float steer)
        {
            if (wheel == null) return;

            wheel.localRotation = rest * Quaternion.Euler(spin, steer, 0f);
        }

        private void TickExperience(float distance)
        {
            if (_xpMeter == null) return;

            var effectiveTop = _tuning.MaxForwardSpeed * _effects.TopSpeedMultiplier;
            _xpMeter.Advance(distance, _state.ForwardSpeed, effectiveTop);
            if (!_xpMeter.TryFlush(out var xp)) return;

            _totalXpAwarded += xp;
            var stats = _driver != null ? _driver.Stats : null;
            if (stats != null) stats.RecordDrivingExperience(xp);
        }

        private void CacheParts()
        {
            if (_partsCached) return;

            _partsCached = true;
            _seatAnchor = ResolveSeatAnchor();

            var lod0 = VehicleBounds.FindLod0(transform);
            if (lod0 == null) return;

            var transforms = lod0.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var candidate = transforms[i];
                if (candidate == null) continue;

                CacheWheel(candidate, "_Wheel_FL", ref _wheelFrontLeft, ref _restFrontLeft);
                CacheWheel(candidate, "_Wheel_FR", ref _wheelFrontRight, ref _restFrontRight);
                CacheWheel(candidate, "_Wheel_RL", ref _wheelRearLeft, ref _restRearLeft);
                CacheWheel(candidate, "_Wheel_RR", ref _wheelRearRight, ref _restRearRight);
            }
        }

        private void CacheWheel(Transform candidate, string suffix, ref Transform wheel, ref Quaternion rest)
        {
            if (wheel != null) return;
            if (!candidate.name.EndsWith(suffix, StringComparison.Ordinal)) return;

            wheel = candidate;
            rest = candidate.localRotation;
            _wheelRadius = ResolveWheelRadius(candidate);
        }

        private static float ResolveWheelRadius(Transform wheel)
        {
            var renderer = wheel.GetComponent<MeshRenderer>();
            if (renderer == null) return DefaultWheelRadius;

            var radius = renderer.localBounds.extents.y;
            return radius > WheelRadiusMinimum ? radius : DefaultWheelRadius;
        }

        private Transform ResolveSeatAnchor()
        {
            var existing = transform.Find("SeatAnchor");
            if (existing != null) return existing;

            var anchor = new GameObject("SeatAnchor");
            anchor.transform.SetParent(transform, false);
            anchor.transform.localPosition = Vector3.zero;
            anchor.transform.localRotation = Quaternion.identity;
            return anchor.transform;
        }
    }
}
