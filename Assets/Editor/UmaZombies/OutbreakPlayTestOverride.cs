#if UNITY_EDITOR
// OutbreakPlayTestOverride.cs
// Editor-only override that starts a play session as if the player flags -worldStartDay,
// -worldStartHour and -outbreakRampDays had been passed. The Editor cannot pass those flags
// (GetCommandLineArgs returns the Editor's own args) and a static set before play is lost in the
// play-mode domain reload, so the values live in SessionState and are applied from an
// [InitializeOnLoad] update hook once the session is running. Nothing is ever saved.
//
// The override lands AFTER both command-line readers:
//   * DayNightController reads its flags in Start (DayNightController.cs:141 -> :173); the public
//     SetDayNumber/SetHour setters mark the fields externally set, so Start cannot clobber them.
//   * OutbreakGate parses lazily on the first getter (OutbreakGate.cs:335-343); reading RampDays here
//     forces that parse, then the public setter overrides it.
//
// Drive it from AgentScripts/UmaZombies/SlotPlay.cs: ArmFullOutbreak / Status / Disarm.

using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Environment;
using Zombera.Systems;

namespace Zombera.Editor
{
    /// <summary>
    ///     Carries a full-outbreak play-test start across the play-mode domain reload. SessionState keys
    ///     are read in the new domain and applied through public game API only; nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class OutbreakPlayTestOverride
    {
        /// <summary>SessionState key for the starting day; -1 means off.</summary>
        public const string WorldStartDayKey = "Zombera.PlayTest.WorldStartDay";

        /// <summary>SessionState key for the starting hour; -1 means off.</summary>
        public const string WorldStartHourKey = "Zombera.PlayTest.WorldStartHour";

        /// <summary>SessionState key for the outbreak ramp length; -1 means off.</summary>
        public const string OutbreakRampDaysKey = "Zombera.PlayTest.OutbreakRampDays";

        private const int Off = -1;
        private const double ClockWaitSeconds = 180.0;
        private const double ClockScanIntervalSeconds = 1.0;

        private static bool _polling;
        private static int _clockSeenFrame = -1;
        private static double _playStartedAt;
        private static double _nextClockScanAt;
        private static DayNightController _clock;

        static OutbreakPlayTestOverride()
        {
            if (HasAnyKey()) StartPolling();
        }

        /// <summary>
        ///     Sets the three session keys and arms the next play session. A negative value turns that
        ///     key off. Returns a one-line status; the values are never saved.
        /// </summary>
        public static string Arm(int day, float hour, int rampDays)
        {
            StoreInt(WorldStartDayKey, day);
            StoreFloat(WorldStartHourKey, hour);
            StoreInt(OutbreakRampDaysKey, rampDays);

            _clock = null;
            _clockSeenFrame = -1;
            _playStartedAt = 0.0;
            _nextClockScanAt = 0.0;
            if (HasAnyKey()) StartPolling();

            return "armed: worldStartDay=" + KeyInt(WorldStartDayKey) +
                   " worldStartHour=" + KeyFloat(WorldStartHourKey) +
                   " outbreakRampDays=" + KeyInt(OutbreakRampDaysKey) +
                   " (applies on entering play mode; not saved)";
        }

        /// <summary>Clears every session key and stops waiting. Returns a one-line status.</summary>
        public static string Disarm()
        {
            SessionState.EraseInt(WorldStartDayKey);
            SessionState.EraseFloat(WorldStartHourKey);
            SessionState.EraseInt(OutbreakRampDaysKey);
            StopPolling();
            return "disarmed: play-test world keys cleared (not saved)";
        }

        private static void OnEditorUpdate()
        {
            if (!EditorApplication.isPlaying)
            {
                ResetWait();
                return;
            }

            if (!HasAnyKey())
            {
                StopPolling();
                return;
            }

            if (_playStartedAt <= 0.0) _playStartedAt = EditorApplication.timeSinceStartup;
            if (!ReadyToApply()) return;

            Apply();
        }

        private static bool ReadyToApply()
        {
            if (!NeedsClock()) return true;

            if (ResolveClock() == null)
            {
                _clockSeenFrame = -1;
                return EditorApplication.timeSinceStartup - _playStartedAt >= ClockWaitSeconds;
            }

            if (_clockSeenFrame < 0)
            {
                // Start runs before the first Update of this frame, so applying on the next frame is
                // strictly after DayNightController's own command-line read.
                _clockSeenFrame = Time.frameCount;
                return false;
            }

            return Time.frameCount > _clockSeenFrame;
        }

        private static void Apply()
        {
            var builder = new StringBuilder("[OutbreakPlayTestOverride]");
            AppendClock(builder, KeyInt(WorldStartDayKey), KeyFloat(WorldStartHourKey));
            AppendRamp(builder, KeyInt(OutbreakRampDaysKey));
            builder.Append(" (not saved)");

            Debug.Log(builder.ToString());
            StopPolling();
        }

        private static void AppendClock(StringBuilder builder, int day, float hour)
        {
            if (day == Off && hour == Off) return;

            var clock = ResolveClock();
            if (clock == null)
            {
                builder.Append(" clock=UNAVAILABLE (no DayNightController; requested day=")
                    .Append(day).Append(" hour=").Append(Format(hour)).Append("; not applied)");
                return;
            }

            if (day != Off)
            {
                clock.SetDayNumber(day);
                builder.Append(" worldStartDay=").Append(clock.DayNumber);
            }

            if (hour == Off) return;

            clock.SetHour(hour);
            builder.Append(" worldStartHour=").Append(Format(clock.CurrentHour));
        }

        private static void AppendRamp(StringBuilder builder, int rampDays)
        {
            if (rampDays == Off) return;

            _ = OutbreakGate.RampDays; // force the once-per-domain command-line parse before overriding it
            OutbreakGate.RampDays = rampDays;
            builder.Append(" outbreakRampDays=").Append(Format(OutbreakGate.RampDays));
        }

        private static DayNightController ResolveClock()
        {
            if (_clock != null) return _clock;

            var now = EditorApplication.timeSinceStartup;
            if (now < _nextClockScanAt) return null;

            _nextClockScanAt = now + ClockScanIntervalSeconds;

            // Instance is not touched before Awake: its getter logs a warning, and a Boot-scene poll
            // would otherwise emit that warning once per domain before the world scene exists.
            _clock = Object.FindFirstObjectByType<DayNightController>(FindObjectsInactive.Include);
            return _clock;
        }

        private static bool NeedsClock()
        {
            return KeyInt(WorldStartDayKey) != Off || KeyFloat(WorldStartHourKey) != Off;
        }

        private static bool HasAnyKey()
        {
            return KeyInt(WorldStartDayKey) != Off ||
                   KeyFloat(WorldStartHourKey) != Off ||
                   KeyInt(OutbreakRampDaysKey) != Off;
        }

        private static int KeyInt(string key)
        {
            return SessionState.GetInt(key, Off);
        }

        private static float KeyFloat(string key)
        {
            return SessionState.GetFloat(key, Off);
        }

        private static void StoreInt(string key, int value)
        {
            if (value < 0) SessionState.EraseInt(key);
            else SessionState.SetInt(key, value);
        }

        private static void StoreFloat(string key, float value)
        {
            if (value < 0f || float.IsNaN(value) || float.IsInfinity(value)) SessionState.EraseFloat(key);
            else SessionState.SetFloat(key, value);
        }

        private static string Format(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static void ResetWait()
        {
            _clock = null;
            _clockSeenFrame = -1;
            _playStartedAt = 0.0;
            _nextClockScanAt = 0.0;
        }

        private static void StartPolling()
        {
            if (_polling) return;

            _polling = true;
            EditorApplication.update += OnEditorUpdate;
        }

        private static void StopPolling()
        {
            if (!_polling) return;

            _polling = false;
            EditorApplication.update -= OnEditorUpdate;
        }
    }
}
#endif
