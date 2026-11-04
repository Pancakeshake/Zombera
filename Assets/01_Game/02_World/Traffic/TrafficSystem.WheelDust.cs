using UnityEngine;
using Zombera.Core.Simulation;
using Zombera.Vfx;

namespace Zombera.World.Traffic
{
    // Wheel dust for the nearest moving cars. The selection is pure (TrafficWheelDustSelector); this half
    // owns the one handle per car, the rear-axle pose and every release path (despawn, return-all, detach,
    // disable and destroy). The set is measured from the camera so no handle is held on a car the VFX LOD
    // would only ever cull.
    public sealed partial class TrafficSystem
    {
        private const string WheelDustKeyId = "wheel.dust";
        private const float WheelDustMinimumSpeedMetersPerSecond = 0.5f;
        private const float WheelDustReleaseFadeSeconds = 0.5f;
        private const float WheelDustRetrySeconds = 0.5f;
        private const int MaxWheelDustCars = 16; // definition max
        private const float WheelDustCameraRefreshSeconds = 1f;

        [Header("Wheel dust")]
        [Tooltip("How many of the nearest moving cars emit wheel dust. 0 turns the effect off.")]
        [SerializeField, Min(0)] private int _wheelDustCarCount = 4;

        [Tooltip(
            "Cars farther than this from the camera (3D metres) never get a handle. Keep it under the VFX " +
            "definition's mid distance (60 m) so every held handle is at worst Mid, never Cull.")]
        [SerializeField, Min(0f)] private float _wheelDustMaxCameraDistance = 55f;

        [Tooltip("Speed at which an emitter runs at its authored rate; slower cars run proportionally lighter.")]
        [SerializeField, Min(0.1f)] private float _wheelDustFullRateSpeed = 13f;

        [Tooltip("Metres behind the car origin the rear-axle dust point sits.")]
        [SerializeField, Min(0f)] private float _wheelDustRearOffset = 1.4f;

        private Vector3[] _wheelDustPositions = System.Array.Empty<Vector3>();
        private float[] _wheelDustSpeeds = System.Array.Empty<float>();
        private int[] _wheelDustSelected = System.Array.Empty<int>();
        private Camera _wheelDustCamera;
        private float _wheelDustCameraRefreshAt;

        /// <summary>
        ///     Read-only view of the bound car at <paramref name="index" /> for the play probe: its id, the
        ///     wheel-dust handle, whether the latch is held, whether the last pass selected it and the speed
        ///     copied from the last step. False out of range. Changes no state and allocates nothing.
        /// </summary>
        public bool TryGetWheelDust(int index, out int carId, out VfxHandle handle, out bool held,
            out bool selected, out float speed)
        {
            if ((uint)index >= (uint)_cars.Count)
            {
                carId = 0;
                handle = default;
                held = false;
                selected = false;
                speed = 0f;
                return false;
            }

            var car = _cars[index];
            carId = car.Id;
            handle = car.WheelDust;
            held = car.WheelDustActive;
            selected = car.WheelDustSelected;
            speed = car.SpeedMetersPerSecond;
            return true;
        }

        /// <summary>
        ///     Runs after the car transforms are written, so every position is this frame's pose. Allocates
        ///     nothing while the car set is stable: the scratch arrays and the selection array are reused.
        /// </summary>
        private void UpdateWheelDust()
        {
            var carCount = _cars.Count;
            var wanted = Mathf.Clamp(_wheelDustCarCount, 0, MaxWheelDustCars);
            if (carCount == 0 || wanted == 0)
            {
                ReleaseAllWheelDust();
                return;
            }

            EnsureWheelDustBuffers(carCount, wanted);
            for (var i = 0; i < carCount; i++)
            {
                var car = _cars[i];
                car.WheelDustSelected = false;
                _wheelDustPositions[i] = car.Instance != null ? car.Instance.transform.position : car.Position;
                _wheelDustSpeeds[i] = car.SpeedMetersPerSecond;
            }

            var selected = TrafficWheelDustSelector.SelectNearestWithinDistance(_wheelDustPositions,
                _wheelDustSpeeds, carCount, ResolveWheelDustReference(), wanted,
                WheelDustMinimumSpeedMetersPerSecond, _wheelDustMaxCameraDistance, _wheelDustSelected);
            var now = Time.time;
            for (var i = 0; i < selected; i++)
            {
                var car = _cars[_wheelDustSelected[i]];
                car.WheelDustSelected = true;
                WriteWheelDust(car, now);
            }

            ReleaseDroppedWheelDust(carCount);
        }

        /// <summary>
        ///     Acquires on entry to the set, then moves and rates the held handle every frame. A refused
        ///     acquire leaves the car un-latched and stamps a retry time, so it tries again later.
        /// </summary>
        private void WriteWheelDust(TrafficCarAgent car, float now)
        {
            var instance = car.Instance;
            var rotation = instance != null ? instance.transform.rotation : RotationFor(car.Tangent);
            var position = instance != null
                ? instance.transform.position - instance.transform.forward * _wheelDustRearOffset
                : car.Position;

            if (!car.WheelDustActive)
            {
                if (!TrafficWheelDustSelector.ShouldAttemptAcquire(car.WheelDustActive, now, car.WheelDustRetryAt))
                    return;

                // Resolve the key at each attempt: it is a dictionary lookup on a const string, and a key
                // cached across a director rebuild or a gated session can be stale or the wrong effect.
                var key = VfxService.Key(WheelDustKeyId);
                var handle = VfxService.Acquire(key, position, rotation, VfxPriority.Ambient);
                if (!handle.IsValid)
                {
                    car.WheelDustRetryAt = now + WheelDustRetrySeconds;
                    return;
                }

                car.WheelDust = handle;
                car.WheelDustActive = true;
                car.WheelDustRetryAt = 0f;
            }

            VfxService.Move(car.WheelDust, position, rotation);
            VfxService.SetRate(car.WheelDust,
                TrafficWheelDustSelector.RateForSpeed(car.SpeedMetersPerSecond, _wheelDustFullRateSpeed));
        }

        /// <summary>Releases every handle whose car was not selected this frame; the latch makes it once.</summary>
        private void ReleaseDroppedWheelDust(int carCount)
        {
            for (var i = 0; i < carCount; i++)
            {
                var car = _cars[i];
                if (TrafficWheelDustSelector.ShouldRelease(car.WheelDustActive, car.WheelDustSelected))
                    ReleaseWheelDust(car);
            }
        }

        /// <summary>Idempotent: releasing twice is a no-op because the latch is cleared here.</summary>
        private void ReleaseWheelDust(TrafficCarAgent car)
        {
            // A car re-entering the set tries at once, even if its last refused acquire set a later stamp.
            car.WheelDustRetryAt = 0f;
            if (!car.WheelDustActive) return;

            VfxService.Release(car.WheelDust, WheelDustReleaseFadeSeconds);
            car.WheelDust = default;
            car.WheelDustActive = false;
            car.WheelDustSelected = false;
        }

        /// <summary>Used by OnDisable/OnDestroy and by every path that empties or rebuilds the car set.</summary>
        private void ReleaseAllWheelDust()
        {
            for (var i = 0; i < _cars.Count; i++) ReleaseWheelDust(_cars[i]);
        }

        /// <summary>
        ///     The point the set is measured against: the camera position when one exists, else the focus Tick
        ///     already cached or the player. <c>Camera.main</c> is cached and re-resolved at most once a second,
        ///     never every frame.
        /// </summary>
        private Vector3 ResolveWheelDustReference()
        {
            var now = Time.unscaledTime;
            if (now >= _wheelDustCameraRefreshAt)
            {
                _wheelDustCamera = Camera.main;
                _wheelDustCameraRefreshAt = now + WheelDustCameraRefreshSeconds;
            }

            return _wheelDustCamera != null ? _wheelDustCamera.transform.position : ResolveWheelDustFocus();
        }

        /// <summary>
        ///     The no-camera fallback: the camera focus Tick already cached, with the player as the fallback
        ///     when no camera resolved one. Never a scene search.
        /// </summary>
        private Vector3 ResolveWheelDustFocus()
        {
            if (SimulationLod.HasFocus) return _focus;
            return _playerTransform != null ? _playerTransform.position : _focus;
        }

        /// <summary>Grows the reused arrays only when the car count or N first exceeds their capacity.</summary>
        private void EnsureWheelDustBuffers(int carCount, int wanted)
        {
            if (_wheelDustPositions.Length < carCount)
            {
                _wheelDustPositions = new Vector3[carCount];
                _wheelDustSpeeds = new float[carCount];
            }

            if (_wheelDustSelected.Length < wanted) _wheelDustSelected = new int[wanted];
        }
    }
}
