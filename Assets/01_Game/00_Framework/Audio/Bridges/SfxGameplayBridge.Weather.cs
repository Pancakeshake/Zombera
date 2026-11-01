// Scope: weather beds and thunder, created from the serialized library/service and ticked every frame.

#region

using UnityEngine;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: owns the <see cref="SfxWeatherLayer" /> and ticks it
    ///     before the bridge's other per-frame work, including outside a world session (where it fades out).
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        // Weather ambience and thunder are off with the rest of the ambience; the cues stay on disk.
        [SerializeField] private bool _weatherAudioEnabled;

        // Plain C# object, not a Unity object: safe as a field initializer, but created in OnEnable.
        private SfxWeatherLayer _weather;

        private void CreateWeatherLayer()
        {
            if (!_weatherAudioEnabled) return;
            DisposeWeatherLayer();
            _weather = new SfxWeatherLayer(
                Resolve(SfxCueKind.AmbRainLight),
                Resolve(SfxCueKind.AmbRainHeavy),
                Resolve(SfxCueKind.AmbStormWind),
                Resolve(SfxCueKind.ThunderStrike),
                Resolve(SfxCueKind.ThunderDistant),
                ResolveService());
        }

        private void DisposeWeatherLayer()
        {
            if (_weather == null) return;
            _weather.Dispose();
            _weather = null;
        }

        private void TickWeather()
        {
            if (!_weatherAudioEnabled) return;
            if (_weather == null) CreateWeatherLayer();
            if (_weather != null) _weather.Tick(Time.deltaTime, GameplayActive());
        }
    }
}
