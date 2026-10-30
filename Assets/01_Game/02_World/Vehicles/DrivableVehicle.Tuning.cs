// Scope: per-car tuning configuration plus the serialized handling overrides used when a designer tunes one car.
using UnityEngine;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        [Header("Handling override")]
        [SerializeField] private bool _overrideTuning;
        [SerializeField] private float _maxForwardSpeed = 28f;
        [SerializeField] private float _maxReverseSpeed = 6f;
        [SerializeField] private float _acceleration = 6.5f;
        [SerializeField] private float _reverseAcceleration = 4f;
        [SerializeField] private float _brakeDeceleration = 12f;
        [SerializeField] private float _rollingDeceleration = 0.6f;
        [SerializeField] private float _aeroDrag = 0.0025f;
        [SerializeField] private float _maxSteerDegrees = 32f;
        [SerializeField] private float _highSpeedSteerFactor = 0.35f;
        [SerializeField] private float _steerRateDegrees = 120f;
        [SerializeField] private float _steerReturnRateDegrees = 180f;
        [SerializeField] private float _wheelbase = 2.7f;
        [SerializeField] private float _lateralGrip = 8f;
        [SerializeField] private float _handbrakeGrip = 1.5f;
        [SerializeField] private float _handbrakeDeceleration = 6f;
        [SerializeField] private float _maxLateralAcceleration = 9f;
        [SerializeField] private float _maxHealth = 100f;

        [Header("Collision")]
        [SerializeField] private bool _useNavMeshWalls = true;

        /// <summary>
        ///     Resolves the model's tuning and footprint on the first seat and leaves them alone afterwards, so an
        ///     owned car re-entered later keeps the health a previous crash took off it.
        /// </summary>
        public void Configure(DrivingTuning drivingTuning)
        {
            _drivingTuning = drivingTuning ?? new DrivingTuning();
            if (_tuning != null) return;

            _modelName = VehicleBounds.ResolveModelName(transform);
            _footprint = VehicleBounds.ComputeFootprint(transform);
            _tuning = _overrideTuning ? BuildOverrideTuning() : VehicleModelResolver.ResolveTuning(_modelName);
            _xpMeter = new DrivingXpMeter(_drivingTuning);
            _state.Health = _tuning.MaxHealth;
        }

        private VehicleTuning BuildOverrideTuning()
        {
            return new VehicleTuning
            {
                MaxForwardSpeed = _maxForwardSpeed,
                MaxReverseSpeed = _maxReverseSpeed,
                Acceleration = _acceleration,
                ReverseAcceleration = _reverseAcceleration,
                BrakeDeceleration = _brakeDeceleration,
                RollingDeceleration = _rollingDeceleration,
                AeroDrag = _aeroDrag,
                MaxSteerDegrees = _maxSteerDegrees,
                HighSpeedSteerFactor = _highSpeedSteerFactor,
                SteerRateDegrees = _steerRateDegrees,
                SteerReturnRateDegrees = _steerReturnRateDegrees,
                Wheelbase = _wheelbase,
                LateralGrip = _lateralGrip,
                HandbrakeGrip = _handbrakeGrip,
                HandbrakeDeceleration = _handbrakeDeceleration,
                MaxLateralAcceleration = _maxLateralAcceleration,
                MaxHealth = _maxHealth
            };
        }
    }
}
