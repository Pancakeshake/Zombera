// Scope: restoring a saved car's pose, health and parked identity without seating a driver or registering audio.
using System;
using UnityEngine;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private float _homeX;
        private float _homeZ;
        private string _saveSourceName = string.Empty;
        private string _saveModelKey = string.Empty;
        private int _armourLevel;
        private bool _hasHome;
        private bool _hasSaveIdentity;
        private bool _saveTraffic;
        private int _trafficExclusionHandle = -1;

        public float HomeX => _homeX;
        public float HomeZ => _homeZ;
        public bool HasHome => _hasHome;
        public string SaveSourceName => _saveSourceName;
        public string SaveModelKey => _saveModelKey;
        public bool IsSaveTraffic => _saveTraffic;
        public int ArmourLevel => _armourLevel;

        /// <summary>Adds one fitted plate, never above <paramref name="maxLevel" />.</summary>
        public void AddArmourLevel(int maxLevel)
        {
            if (maxLevel <= 0) return;
            if (_armourLevel >= maxLevel) return;

            _armourLevel++;
        }

        /// <summary>The traffic spawn-exclusion owning this car's restore spot; -1 when none is held.</summary>
        public int TrafficExclusionHandle => _trafficExclusionHandle;

        internal void SetTrafficExclusionHandle(int handle)
        {
            _trafficExclusionHandle = handle;
        }

        /// <summary>Keeps the prefab key a restore spawned from so the next save does not have to re-derive it.</summary>
        public void SetModelKeyForSave(string modelKey)
        {
            if (!string.IsNullOrEmpty(modelKey)) _saveModelKey = modelKey;
        }

        /// <summary>
        ///     Records the parked spot and source on the first entry, before the car is reparented. A car restored
        ///     from a save already carries both, so re-entering it never overwrites its original home.
        /// </summary>
        public void CaptureHomeForSave(bool traffic, string sourceName)
        {
            if (!_hasHome)
            {
                _hasHome = true;
                _homeX = transform.position.x;
                _homeZ = transform.position.z;
            }

            if (_hasSaveIdentity) return;

            _hasSaveIdentity = true;
            _saveTraffic = traffic;
            _saveSourceName = traffic ? string.Empty : sourceName ?? string.Empty;
        }

        /// <summary>
        ///     Restores a car from a save entry: configures it, writes the saved state and grounding, marks it owned
        ///     and leaves the driver seat empty. Health zero stays a wreck, and no engine audio is registered.
        /// </summary>
        public void RestoreFromSave(
            float x,
            float z,
            float yaw,
            float health,
            int armourLevel,
            float homeX,
            float homeZ,
            string kind,
            string sourceName)
        {
            Configure(_drivingTuning);

            _state.X = x;
            _state.Z = z;
            _state.Yaw = yaw;
            _state.ForwardSpeed = 0f;
            _state.LateralSpeed = 0f;
            _state.SteerAngle = 0f;
            _state.Health = Mathf.Max(0f, health);
            _accumulator = 0f;
            _groundingTimer = 0f;
            _isOwned = true;
            _armourLevel = Mathf.Max(0, armourLevel);

            _hasHome = true;
            _homeX = homeX;
            _homeZ = homeZ;
            _hasSaveIdentity = true;
            _saveTraffic = !string.Equals(kind, VehicleRestoreKinds.Parked, StringComparison.Ordinal);
            _saveSourceName = _saveTraffic ? string.Empty : sourceName ?? string.Empty;

            SnapGrounding();
        }
    }
}
