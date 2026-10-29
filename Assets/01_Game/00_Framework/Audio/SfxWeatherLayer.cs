// Scope: the live weather beds and thunder for SfxGameplayBridge. Plain class, created in OnEnable.

using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.Audio
{
    /// <summary>
    ///     Three fading ambient beds (light rain, heavy rain, storm wind) plus scheduled thunder.
    ///     Owns no Unity object: it drives <see cref="SfxService" /> loops by handle and caches the
    ///     weather targets, recomputing them on <c>GameEnvironment.WeatherChanged</c>.
    /// </summary>
    public sealed class SfxWeatherLayer
    {
        private const string TagRainLight = "weather.amb.rainlight";
        private const string TagRainHeavy = "weather.amb.rainheavy";
        private const string TagStormWind = "weather.amb.stormwind";
        private const string TagThunder = "weather.thunder";
        private const float FadeSeconds = 3f;

        private readonly SfxCue _rainLightCue;
        private readonly SfxCue _rainHeavyCue;
        private readonly SfxCue _stormWindCue;
        private readonly SfxCue _thunderStrikeCue;
        private readonly SfxCue _thunderDistantCue;
        private readonly SfxService _service;
        private readonly SfxThunderScheduler _thunder;

        private SfxWeatherTargets _targets;
        private int _rainLightHandle;
        private int _rainHeavyHandle;
        private int _stormWindHandle;
        private float _rainLightGain;
        private float _rainHeavyGain;
        private float _stormWindGain;
        private bool _subscribed;
        private bool _disposed;

        public SfxWeatherLayer(SfxCue rainLight, SfxCue rainHeavy, SfxCue stormWind, SfxCue thunderStrike,
            SfxCue thunderDistant, SfxService service)
        {
            _rainLightCue = rainLight;
            _rainHeavyCue = rainHeavy;
            _stormWindCue = stormWind;
            _thunderStrikeCue = thunderStrike;
            _thunderDistantCue = thunderDistant;
            _service = service;
            _thunder = new SfxThunderScheduler(new System.Random());
            _targets = ReadTargets();
            GameEnvironment.WeatherChanged += OnWeatherChanged;
            _subscribed = true;
        }

        public SfxWeatherTargets Targets => _targets;

        /// <summary>One gain step: a full 0 -> 1 fade takes <see cref="FadeSeconds" /> seconds.</summary>
        public static float FadeStep(float current, float target, float dt)
        {
            return Mathf.MoveTowards(current, target, Mathf.Max(0f, dt) / FadeSeconds);
        }

        public void Tick(float dt, bool worldActive)
        {
            if (_disposed) return;
            var targets = worldActive ? _targets : default;
            AdvanceBed(_rainLightCue, targets.Light, TagRainLight, ref _rainLightHandle, ref _rainLightGain, dt);
            AdvanceBed(_rainHeavyCue, targets.Heavy, TagRainHeavy, ref _rainHeavyHandle, ref _rainHeavyGain, dt);
            AdvanceBed(_stormWindCue, targets.StormWind, TagStormWind, ref _stormWindHandle, ref _stormWindGain, dt);

            var eventKind = _thunder.Tick(dt, worldActive && targets.Strikes, worldActive && targets.Distant);
            if (eventKind == SfxThunderEvent.Strike) PlayThunder(_thunderStrikeCue);
            else if (eventKind == SfxThunderEvent.Distant) PlayThunder(_thunderDistantCue);
        }

        /// <summary>Stops every bed and drops the weather subscription. Safe to call twice.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed)
            {
                GameEnvironment.WeatherChanged -= OnWeatherChanged;
                _subscribed = false;
            }

            if (_service == null) return;
            StopBed(_rainLightHandle);
            StopBed(_rainHeavyHandle);
            StopBed(_stormWindHandle);
            _rainLightHandle = 0;
            _rainHeavyHandle = 0;
            _stormWindHandle = 0;
        }

        private static SfxWeatherTargets ReadTargets()
        {
            return SfxWeatherMix.Targets(GameEnvironment.WeatherId, GameEnvironment.Rain01);
        }

        private void OnWeatherChanged(string weatherId)
        {
            if (_disposed) return;
            _targets = ReadTargets();
        }

        private void AdvanceBed(SfxCue cue, float target, string tag, ref int handle, ref float gain, float dt)
        {
            if (_service == null || cue == null) return;
            if (handle == 0 && target > 0f)
            {
                handle = _service.StartLoop(cue, null, tag);
                if (handle != 0) _service.SetLoopParams(handle, 0f, 1f);
                gain = 0f;
            }

            gain = FadeStep(gain, target, dt);
            if (handle == 0) return;
            if (target <= 0f && gain <= 0f)
            {
                _service.StopLoop(handle);
                handle = 0;
                gain = 0f;
                return;
            }

            _service.SetLoopParams(handle, cue.Volume * gain, 1f);
        }

        private void PlayThunder(SfxCue cue)
        {
            if (_service == null) return;
            _service.Play2D(cue, TagThunder);
        }

        private void StopBed(int handle)
        {
            if (handle != 0) _service.StopLoop(handle);
        }
    }
}
