// DayNightController.EnviroSync.cs
// Enviro detection and push policy for the world clock. Kept out of the primary file (which owns the Unity
// lifecycle and the public clock API) so the controller stays under the 500-line rule. This partial owns the
// probe cadence, instance-change re-detection, the Start-time fallback and the forced-resync entry point.

#region

using UnityEngine;
using Zombera.Core.Environment;

#endregion

namespace Zombera.Environment
{
    public sealed partial class DayNightController
    {
        private bool _enviroDetected;
        private bool _enviroSyncArmed;
        private bool _enviroManagerChanged;
        private float _nextEnviroProbeAt;

        /// <summary>True while this controller is successfully pushing its clock into a live Enviro manager.</summary>
        public bool IsDrivingEnviro { get; private set; }

        /// <summary>Instance id of the Enviro manager being driven, or 0 when not driving.</summary>
        public int EnviroInstanceId { get; private set; }

        private float EnviroProbeInterval => Mathf.Max(0.1f, enviroProbeIntervalSeconds);

        private DayNightCalendarDate EnviroCalendar =>
            new(enviroBaseYear, enviroBaseMonth, enviroBaseDay);

        private void OnEnable()
        {
            GameEnvironment.ClockResyncRequested += ForceEnviroResync;
        }

        private void OnDisable()
        {
            GameEnvironment.ClockResyncRequested -= ForceEnviroResync;
            SetEnviroDriving(false);
        }

        private void SetEnviroDriving(bool driving, int instanceId = 0)
        {
            if (!driving)
            {
                if (!IsDrivingEnviro) return;

                IsDrivingEnviro = false;
                EnviroInstanceId = 0;
                Debug.Log("[DayNightController] Enviro driving DISENGAGED", this);
                return;
            }

            if (IsDrivingEnviro && EnviroInstanceId == instanceId) return;

            if (IsDrivingEnviro)
                Debug.Log("[DayNightController] Enviro driving DISENGAGED", this);

            IsDrivingEnviro = true;
            EnviroInstanceId = instanceId;
            Debug.Log($"[DayNightController] Enviro driving ENGAGED (instance {instanceId})", this);
        }

        /// <summary>
        ///     Forces Enviro to re-read this controller's current (day, hour). Called by the world backend after
        ///     Configure/Restore and by the save provider after the loaded clock has been applied, so the pushed
        ///     value is the last write.
        /// </summary>
        public void ForceEnviroResync()
        {
            if (!driveEnviroTimeWhenPresent) return;

            _enviroDetected = _enviroBridge.DetectEnviro(out var managerChanged);
            if (managerChanged) _enviroManagerChanged = true;

            if (!_enviroDetected)
            {
                _enviroSyncArmed = false;
                SetEnviroDriving(false);
                ApplyAll(NormalizedTime, true);
                return;
            }

            _enviroSyncArmed = true;
            if (_enviroBridge.SyncTime(CurrentHour, DayNumber, true, EnviroCalendar))
            {
                _enviroManagerChanged = false;
                SetEnviroDriving(true, _enviroBridge.ManagerInstanceId);
                return;
            }

            _enviroSyncArmed = false;
            SetEnviroDriving(false);
            _enviroManagerChanged = true;
            _nextEnviroProbeAt = Time.unscaledTime + EnviroProbeInterval;
            ApplyAll(NormalizedTime, true);
        }

        /// <summary>First Start-time Enviro decision. Returns true when Start must not run the local applier.</summary>
        private bool TryStartEnviro()
        {
            _nextEnviroProbeAt = Time.unscaledTime + EnviroProbeInterval;
            _enviroDetected = _enviroBridge.DetectEnviro(out var managerChanged);
            if (managerChanged) _enviroManagerChanged = true;

            if (!_enviroDetected)
            {
                _enviroSyncArmed = false;
                SetEnviroDriving(false);
                return false;
            }

            if (driveEnviroTimeWhenPresent)
            {
                if (_enviroBridge.SyncTime(CurrentHour, DayNumber, true, EnviroCalendar))
                {
                    _enviroSyncArmed = true;
                    SetEnviroDriving(true, _enviroBridge.ManagerInstanceId);
                    return true;
                }

                // The Time module is missing/inactive: keep OUR renderer driving the sky, not nothing.
                _enviroSyncArmed = false;
                SetEnviroDriving(false);
                return false;
            }

            _enviroSyncArmed = false;
            SetEnviroDriving(false);

            if (!disableWhenEnviroPresent) return false;

            enabled = false;
            return true;
        }

        private void ProbeEnviro()
        {
            _enviroDetected = _enviroBridge.DetectEnviro(out var managerChanged);
            if (managerChanged) _enviroManagerChanged = true;

            if (!_enviroDetected)
            {
                _enviroSyncArmed = false;
                SetEnviroDriving(false);
                return;
            }

            if (driveEnviroTimeWhenPresent)
            {
                _enviroSyncArmed = true;
                return;
            }

            _enviroSyncArmed = false;
            SetEnviroDriving(false);
            if (disableWhenEnviroPresent) enabled = false;
        }

        private bool TrySyncEnviro()
        {
            if (!_enviroSyncArmed) return false;

            var forceImmediateUpdate = _enviroManagerChanged;
            _enviroManagerChanged = false;

            if (_enviroBridge.SyncTime(CurrentHour, DayNumber, forceImmediateUpdate, EnviroCalendar))
            {
                SetEnviroDriving(true, _enviroBridge.ManagerInstanceId);
                return true;
            }

            _enviroSyncArmed = false;
            _enviroDetected = false;
            SetEnviroDriving(false);
            _nextEnviroProbeAt = Time.unscaledTime + EnviroProbeInterval;
            return false;
        }

        private bool TrySyncEnviroForced()
        {
            if (!_enviroSyncArmed) return false;

            if (_enviroBridge.SyncTime(CurrentHour, DayNumber, true, EnviroCalendar))
            {
                SetEnviroDriving(true, _enviroBridge.ManagerInstanceId);
                return true;
            }

            _enviroSyncArmed = false;
            SetEnviroDriving(false);
            _nextEnviroProbeAt = Time.unscaledTime + EnviroProbeInterval;
            return false;
        }
    }
}
