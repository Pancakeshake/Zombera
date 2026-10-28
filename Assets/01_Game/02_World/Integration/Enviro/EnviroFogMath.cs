// EnviroFogMath.cs
// Unity-free fog math shared by the runtime backend and the offline harness.
// Must stay free of UnityEngine so it can be linked into a plain .NET project.

using System;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Unity-free "create once per instance id" gate. The backend runs the runtime clone
    /// lifecycle once per Enviro manager and again only when the manager instance changes; the
    /// offline harness exercises this exact struct so a 1000-tick same-id run cannot re-clone.
    /// </summary>
    public struct RuntimeCloneGate
    {
        private int _instanceId;
        private bool _hasInstance;

        public bool IsCurrent(int instanceId) => _hasInstance && _instanceId == instanceId;

        /// <summary>True the first time an id is seen and whenever it changes; false afterwards.</summary>
        public bool NeedsCreate(int instanceId)
        {
            if (_hasInstance && _instanceId == instanceId)
                return false;

            _hasInstance = true;
            _instanceId = instanceId;
            return true;
        }

        public void Reset()
        {
            _hasInstance = false;
            _instanceId = 0;
        }
    }

    /// <summary>
    /// Unity-free throttle for the fog tick. A tick is allowed only when BOTH the elapsed real
    /// time since the last tick reached the interval AND at least <see cref="MinimumFrames"/>
    /// rendered frames have passed, so a frame time longer than the interval can never collapse
    /// the throttle into one tick per frame. The first call always fires.
    /// </summary>
    public struct TickGate
    {
        public const float DefaultIntervalSeconds = 0.25f;
        public const int DefaultMinimumFrames = 8;

        private readonly float _intervalSeconds;
        private readonly int _minimumFrames;
        private bool _hasTicked;
        private float _lastTickTime;
        private int _lastTickFrame;

        public TickGate(float intervalSeconds, int minimumFrames)
        {
            _intervalSeconds = intervalSeconds;
            _minimumFrames = minimumFrames;
            _hasTicked = false;
            _lastTickTime = 0f;
            _lastTickFrame = 0;
        }

        /// <summary>Configured interval, falling back to 0.25 s for a default/clamped gate.</summary>
        public float IntervalSeconds =>
            _intervalSeconds > 0f ? _intervalSeconds : DefaultIntervalSeconds;

        /// <summary>Configured frame minimum, falling back to 8 for a default/clamped gate.</summary>
        public int MinimumFrames =>
            _minimumFrames > 0 ? _minimumFrames : DefaultMinimumFrames;

        /// <summary>True when both the time and the frame-count conditions are satisfied.</summary>
        public bool ShouldTick(float now, int frame)
        {
            if (!_hasTicked)
                return true;
            if (frame - _lastTickFrame < MinimumFrames)
                return false;
            return now - _lastTickTime >= IntervalSeconds;
        }

        public void MarkTicked(float now, int frame)
        {
            _hasTicked = true;
            _lastTickTime = now;
            _lastTickFrame = frame;
        }

        /// <summary>Forgets the last tick so the next call fires (teardown / owner change).</summary>
        public void Reset()
        {
            _hasTicked = false;
            _lastTickTime = 0f;
            _lastTickFrame = 0;
        }
    }

    public static class EnviroFogMath
    {
        /// <summary>Enviro multiplies fogDensity by this before the shader sees it.</summary>
        public const float EnviroDensityScale = 0.01f;

        private static readonly float _log2Of10 = (float)(Math.Log(10.0) / Math.Log(2.0));

        /// <summary>
        /// Inverse of <c>WorldLightMath.VisibilityMetersFromDensity</c>: the density whose
        /// ~90% occlusion distance is <paramref name="visibilityMeters"/>.
        /// </summary>
        public static float DensitySumForVisibilityMeters(float visibilityMeters)
        {
            if (!(visibilityMeters > 0f))
                return 0f;

            return _log2Of10 / (visibilityMeters * EnviroDensityScale);
        }

        /// <summary>~90% occlusion distance for a combined fogDensity + fogDensity2.</summary>
        public static float VisibilityMetersForDensitySum(float densitySum)
        {
            if (!(densitySum > 0f))
                return float.PositiveInfinity;

            return _log2Of10 / (densitySum * EnviroDensityScale);
        }

        /// <summary>Splits a density sum between Enviro's two height-fog layers.</summary>
        public static void SplitDensity(
            float densitySum,
            float layer1Fraction,
            out float layer1,
            out float layer2)
        {
            var fraction = float.IsNaN(layer1Fraction)
                ? 0.7f
                : Math.Min(1f, Math.Max(0f, layer1Fraction));
            var sum = Math.Max(0f, densitySum);
            layer1 = sum * fraction;
            layer2 = sum - layer1;
        }

        /// <summary>Resolves the authored weather target at a game hour into Enviro values.</summary>
        public static void ResolveForHour(
            WeatherFogTuning tuning,
            float hour,
            out float density1,
            out float density2,
            out float densitySum,
            out float visibilityMeters)
        {
            density1 = 0f;
            density2 = 0f;
            densitySum = 0f;
            visibilityMeters = float.PositiveInfinity;
            if (tuning == null)
                return;

            var baseSum = DensitySumForVisibilityMeters(tuning.VisibilityMeters);
            if (!(baseSum > 0f))
                return;

            var multiplier = Math.Max(0f, tuning.EvaluateDensityMultiplier(hour));
            densitySum = baseSum * multiplier;
            SplitDensity(densitySum, tuning.Layer1Fraction, out density1, out density2);
            visibilityMeters = VisibilityMetersForDensitySum(densitySum);
        }
    }
}
