// Scope: the camera target that trails the ridden horse with velocity look-ahead, positioned after the horse moved.
using UnityEngine;
using Zombera.Driving;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     One scene-root anchor moved in LateUpdate so PlayerFollowCamera follows a point ahead of the horse
    ///     instead of its origin. The horse's own Update has already written the pose by then. Reuses the car's
    ///     pure <see cref="VehicleLookAhead" /> helpers.
    /// </summary>
    public sealed class HorseCameraAnchor : MonoBehaviour
    {
        private const float LookAheadSeconds = 0.35f;
        private const float LookAheadMaxMeters = 8f;
        private const float SmoothTimeConstant = 0.12f;
        private const float HeightAboveHorse = 1.2f;

        private RideableHorse _horse;
        private float _smoothedX;
        private float _smoothedZ;
        private bool _hasPosition;

        /// <summary>Binds the horse to follow; a null horse parks the anchor until the next mount.</summary>
        public void SetHorse(RideableHorse horse)
        {
            _horse = horse;
            if (horse == null)
            {
                _hasPosition = false;
                return;
            }

            var position = horse.transform.position;
            _smoothedX = position.x;
            _smoothedZ = position.z;
            _hasPosition = true;
        }

        private void LateUpdate()
        {
            var horse = _horse;
            if (horse == null) return;

            var body = horse.transform;
            var state = horse.State;
            var radians = state.YawDegrees * Mathf.Deg2Rad;
            var velocityX = state.Speed * Mathf.Sin(radians);
            var velocityZ = state.Speed * Mathf.Cos(radians);

            VehicleLookAhead.Anchor(
                body.position.x,
                body.position.z,
                velocityX,
                velocityZ,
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

            transform.position = new Vector3(_smoothedX, body.position.y + HeightAboveHorse, _smoothedZ);
        }
    }
}
