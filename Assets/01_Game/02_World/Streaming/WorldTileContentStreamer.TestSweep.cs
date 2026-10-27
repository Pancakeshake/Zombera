// Partial scope: the PlayerPrefs-driven virtual focus-point test sweep. The spec
// "dirX,dirZ,distanceMeters,speedMps,delaySeconds" is read and parsed once in Start with invariant
// culture; a synthetic focus point then moves at a fixed unscaled speed and the drain's per-frame
// SetActive time is bucketed for the sweep done line. No allocation per frame.
using System.Globalization;
using UnityEngine;

namespace Zombera.World
{
    public sealed partial class WorldTileContentStreamer
    {
        private const string TestSweepPrefKey = "Zombera.TileStreamer.TestSweep";
        private const float SweepTailSeconds = 3f;

        private bool _sweepConfigured;
        private Vector2 _sweepDirection;
        private float _sweepDistanceMeters;
        private float _sweepSpeedMps;
        private float _sweepDelaySeconds;

        private bool _sweepStarted;
        private bool _sweepStopped;
        private bool _sweepDoneLogged;
        private Vector3 _sweepPoint;
        private float _sweepTravelledMeters;
        private float _sweepStartAtUnscaled;
        private float _sweepStopAtUnscaled;

        private float _readyAtUnscaled;

        private int _sweepFrames;
        private int _sweepActivations;
        private int _sweepDeactivations;
        private int _sweepRebakes;
        private int _sweepOpFramesOver8Ms;
        private int _sweepOpFramesOver16Ms;
        private int _sweepOpFramesOver33Ms;
        private float _sweepMaxFrameOpMs;
        private float _sweepMaxOpMs;

        /// <summary>Reads the sweep spec exactly once; malformed input warns once and is ignored.</summary>
        private void ReadTestSweepSpec()
        {
            var spec = PlayerPrefs.GetString(TestSweepPrefKey, string.Empty);
            if (string.IsNullOrWhiteSpace(spec)) return;

            if (!TryParseTestSweepSpec(spec))
            {
                Debug.LogWarning(LogPrefix + "ignoring malformed TestSweep spec '" + spec +
                                 "' (expected dirX,dirZ,distanceMeters,speedMps,delaySeconds)");
                return;
            }

            _sweepConfigured = true;
        }

        private bool TryParseTestSweepSpec(string spec)
        {
            var parts = spec.Split(',');
            if (parts.Length != 5) return false;
            if (!TryParseInvariant(parts[0], out var dirX)) return false;
            if (!TryParseInvariant(parts[1], out var dirZ)) return false;
            if (!TryParseInvariant(parts[2], out var distance)) return false;
            if (!TryParseInvariant(parts[3], out var speed)) return false;
            if (!TryParseInvariant(parts[4], out var delay)) return false;
            if (!IsFinite(dirX) || !IsFinite(dirZ) || !IsFinite(distance) || !IsFinite(speed) ||
                !IsFinite(delay)) return false;

            var magnitude = Mathf.Sqrt(dirX * dirX + dirZ * dirZ);
            if (magnitude <= 0.0001f || distance <= 0f || speed <= 0f || delay < 0f) return false;

            _sweepDirection = new Vector2(dirX / magnitude, dirZ / magnitude);
            _sweepDistanceMeters = distance;
            _sweepSpeedMps = speed;
            _sweepDelaySeconds = delay;
            return true;
        }

        private static bool TryParseInvariant(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>Per-frame sweep clock: start after the delay, advance, then log the 3 s tail.</summary>
        private void TickSweep()
        {
            if (!_sweepConfigured || !_readyLogged || _sweepDoneLogged) return;

            if (!_sweepStarted)
            {
                TryStartSweep();
                return;
            }

            if (!_sweepStopped)
            {
                AdvanceSweep();
                return;
            }

            if (Time.unscaledTime - _sweepStopAtUnscaled >= SweepTailSeconds) LogSweepDone();
        }

        private void TryStartSweep()
        {
            if (Time.unscaledTime < _readyAtUnscaled + _sweepDelaySeconds) return;
            if (_focusPoints.Count == 0) return;

            _sweepPoint = _focusPoints[0];
            _sweepTravelledMeters = 0f;
            _sweepStartAtUnscaled = Time.unscaledTime;
            _sweepStarted = true;

            Debug.Log(LogPrefix + "sweep start from=" + FormatXz(_sweepPoint) +
                      " dir=" + FormatXz(_sweepDirection) +
                      " distance=" + FormatInvariant(_sweepDistanceMeters, "F1") +
                      " speed=" + FormatInvariant(_sweepSpeedMps, "F2"));
        }

        private void AdvanceSweep()
        {
            var step = _sweepSpeedMps * Time.unscaledDeltaTime;
            var remaining = _sweepDistanceMeters - _sweepTravelledMeters;
            if (step >= remaining)
            {
                step = remaining;
                _sweepStopped = true;
                _sweepStopAtUnscaled = Time.unscaledTime;
            }

            _sweepTravelledMeters += step;
            _sweepPoint += new Vector3(_sweepDirection.x * step, 0f, _sweepDirection.y * step);
        }

        private void LogSweepDone()
        {
            _sweepDoneLogged = true;
            Debug.Log(LogPrefix + "sweep done seconds=" +
                      FormatInvariant(Time.unscaledTime - _sweepStartAtUnscaled, "F1") +
                      " frames=" + _sweepFrames +
                      " activations=" + _sweepActivations +
                      " deactivations=" + _sweepDeactivations +
                      " rebakes=" + _sweepRebakes +
                      " opFramesOver8ms=" + _sweepOpFramesOver8Ms +
                      " opFramesOver16ms=" + _sweepOpFramesOver16Ms +
                      " opFramesOver33ms=" + _sweepOpFramesOver33Ms +
                      " maxFrameOpMs=" + FormatInvariant(_sweepMaxFrameOpMs, "F2") +
                      " maxOpMs=" + FormatInvariant(_sweepMaxOpMs, "F2"));
        }

        /// <summary>Added to the reused focus buffer every tick; real focus points are untouched.</summary>
        private void AppendSweepFocusPoint()
        {
            if (!_sweepStarted) return;
            _focusPoints.Add(_sweepPoint);
        }

        private bool IsSweepRecording()
        {
            return _sweepStarted && !_sweepDoneLogged;
        }

        private void SweepRecordOpMs(float opMs)
        {
            if (!IsSweepRecording()) return;
            if (opMs > _sweepMaxOpMs) _sweepMaxOpMs = opMs;
        }

        private void SweepRecordActivation()
        {
            if (IsSweepRecording()) _sweepActivations++;
        }

        private void SweepRecordDeactivation()
        {
            if (IsSweepRecording()) _sweepDeactivations++;
        }

        private void SweepRecordRebake()
        {
            if (IsSweepRecording()) _sweepRebakes++;
        }

        /// <summary>Per-frame drain SetActive total; the buckets count frames, not ops.</summary>
        private void SweepOnDrainFinished(float frameOpMs)
        {
            if (!IsSweepRecording()) return;

            _sweepFrames++;
            if (frameOpMs > _sweepMaxFrameOpMs) _sweepMaxFrameOpMs = frameOpMs;
            if (frameOpMs > 8f) _sweepOpFramesOver8Ms++;
            if (frameOpMs > 16f) _sweepOpFramesOver16Ms++;
            if (frameOpMs > 33f) _sweepOpFramesOver33Ms++;
        }

        private static string FormatInvariant(float value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string FormatXz(Vector3 point)
        {
            return FormatXz(point.x, point.z);
        }

        private static string FormatXz(Vector2 point)
        {
            return FormatXz(point.x, point.y);
        }

        private static string FormatXz(float x, float z)
        {
            return FormatInvariant(x, "F1") + "," + FormatInvariant(z, "F1");
        }
    }
}
