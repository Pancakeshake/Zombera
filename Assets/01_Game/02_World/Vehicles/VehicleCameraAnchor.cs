// Scope: the camera target that trails the driven car with velocity look-ahead, positioned after the car has moved.
using UnityEngine;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     One scene-root anchor moved in LateUpdate so PlayerFollowCamera follows a point ahead of the car instead
    ///     of the car's origin. The car's own Update has already written the pose by then.
    /// </summary>
    public sealed class VehicleCameraAnchor : MonoBehaviour
    {
        private const float LookAheadSeconds = 0.35f;
        private const float LookAheadMaxMeters = 8f;
        private const float SmoothTimeConstant = 0.12f;
        private const float HeightAboveCar = 1f;

        private DrivableVehicle _vehicle;
        private float _smoothedX;
        private float _smoothedZ;
        private bool _hasPosition;

        /// <summary>Binds the car to follow; a null car parks the anchor until the next seat.</summary>
        public void SetVehicle(DrivableVehicle vehicle)
        {
            _vehicle = vehicle;
            if (vehicle == null)
            {
                _hasPosition = false;
                return;
            }

            var position = vehicle.transform.position;
            _smoothedX = position.x;
            _smoothedZ = position.z;
            _hasPosition = true;
        }

        private void LateUpdate()
        {
            var vehicle = _vehicle;
            if (vehicle == null) return;

            var car = vehicle.transform;
            var state = vehicle.State;
            VehicleLookAhead.Anchor(
                car.position.x,
                car.position.z,
                state.VelocityX,
                state.VelocityZ,
                LookAheadSeconds,
                LookAheadMaxMeters,
                out var targetX,
                out var targetZ);

            if (!_hasPosition)
            {
                _smoothedX = targetX;
                _smoothedZ = targetZ;
                _hasPosition = true;
            }
            else
            {
                var factor = VehicleLookAhead.SmoothFactor(Time.deltaTime, SmoothTimeConstant);
                _smoothedX += (targetX - _smoothedX) * factor;
                _smoothedZ += (targetZ - _smoothedZ) * factor;
            }

            transform.position = new Vector3(_smoothedX, car.position.y + HeightAboveCar, _smoothedZ);
        }
    }
}
