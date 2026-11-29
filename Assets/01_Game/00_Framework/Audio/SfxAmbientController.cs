using UnityEngine;
using UnityEngine.Audio;

namespace Zombera.Audio
{
    /// <summary>
    /// Day/night/wind/city ambient beds on the Ambient bus. Day and night share one equal-power
    /// crossfade, the city bed fades in over them, and the wind bed follows a weather gain. The
    /// fades advance only while one is running. Each bed plays the first clip of its cue.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Ambient Controller")]
    public class SfxAmbientController : MonoBehaviour
    {
        // Ambience is off by the user's choice; the clips stay on disk for whenever it is asked for again.
        [SerializeField] private bool _bedsEnabled;
        [SerializeField] private SfxCue _dayCue;
        [SerializeField] private SfxCue _nightCue;
        [SerializeField] private SfxCue _windCue;
        [SerializeField] private SfxCue _cityCue;
        [SerializeField] private AudioMixerGroup _ambientGroup;
        [SerializeField, Range(0f, 1f)] private float _volume = 0.7f;
        [SerializeField, Range(0f, 1f)] private float _windVolume = 0.35f;
        [SerializeField, Range(0f, 1f)] private float _cityVolume = 0.5f;
        [SerializeField, Min(0.01f)] private float _crossfadeSeconds = 6f;

        private AudioSource _day;
        private AudioSource _night;
        private AudioSource _wind;
        private AudioSource _city;
        private float _night01;
        private float _nightTarget;
        private float _city01;
        private float _cityTarget;
        private float _windGain = 1f;
        private float _windTarget = 1f;
        private bool _fading;

        public bool IsNight => _nightTarget >= 0.5f;

        /// <summary>First clip of the cue; a null cue selects nothing.</summary>
        public static AudioClip ResolveBedClip(SfxCue cue)
        {
            return cue != null ? cue.GetClip(0) : null;
        }

        /// <summary>Cue volume x controller volume x equal-power gain, clamped to [0,1].</summary>
        public static float ResolveBedVolume(SfxCue cue, float controllerVolume, float equalPowerGain)
        {
            if (cue == null) return 0f;
            return MixVolume(cue.Volume, controllerVolume, equalPowerGain);
        }

        /// <summary>Pure volume rule shared by the beds and the tests.</summary>
        public static float MixVolume(float cueVolume, float controllerVolume, float equalPowerGain)
        {
            return Mathf.Clamp01(cueVolume * controllerVolume * Mathf.Clamp01(equalPowerGain));
        }

        private void Awake() => EnsureBeds();

        /// <summary>Fills every bed cue the prefab left empty from the library by kind, then creates
        /// any bed still missing. Safe to call more than once.</summary>
        public void Bind(SfxCueLibrary library)
        {
            if (library != null)
            {
                _dayCue = Fill(_dayCue, library, SfxCueKind.AmbDay);
                _nightCue = Fill(_nightCue, library, SfxCueKind.AmbNight);
                _windCue = Fill(_windCue, library, SfxCueKind.AmbWind);
                _cityCue = Fill(_cityCue, library, SfxCueKind.AmbCity);
            }
            EnsureBeds();
        }

        private static SfxCue Fill(SfxCue authored, SfxCueLibrary library, SfxCueKind kind)
        {
            return authored != null ? authored : library.Get(kind);
        }

        private void EnsureBeds()
        {
            if (!_bedsEnabled) return;
            if (_day == null) _day = CreateBed("AmbientDay", _dayCue);
            if (_night == null) _night = CreateBed("AmbientNight", _nightCue);
            if (_wind == null) _wind = CreateBed("AmbientWind", _windCue);
            if (_city == null) _city = CreateBed("AmbientCity", _cityCue);
            ApplyMix();
        }

        /// <summary>Creates one looping bed; overridable so an EditMode test can count beds without a Unity runtime.</summary>
        protected virtual AudioSource CreateBed(string bedName, SfxCue cue)
        {
            var clip = ResolveBedClip(cue);
            if (clip == null) return null;
            var child = new GameObject(bedName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 0f;
            source.playOnAwake = false;
            source.outputAudioMixerGroup = _ambientGroup;
            source.volume = 0f;
            source.Play();
            return source;
        }

        /// <summary>Starts a crossfade toward the night bed (or back toward the day bed).</summary>
        public void SetNight(bool night) => FadeTo(ref _nightTarget, night ? 1f : 0f);

        /// <summary>Fades the city bed in while the listener is inside a city footprint.</summary>
        public void SetCity(bool inCity) => FadeTo(ref _cityTarget, inCity ? 1f : 0f);

        /// <summary>Fades the wind bed toward a weather gain in [0,1].</summary>
        public void SetWind(float gain01) => FadeTo(ref _windTarget, Mathf.Clamp01(gain01));

        private void FadeTo(ref float target, float value)
        {
            if (Mathf.Approximately(target, value)) return;
            target = value;
            _fading = true;
        }

        private void Update()
        {
            if (!_fading) return;
            var step = Time.unscaledDeltaTime / Mathf.Max(0.01f, _crossfadeSeconds);
            _night01 = Mathf.MoveTowards(_night01, _nightTarget, step);
            _city01 = Mathf.MoveTowards(_city01, _cityTarget, step);
            _windGain = Mathf.MoveTowards(_windGain, _windTarget, step);
            _fading = _night01 != _nightTarget || _city01 != _cityTarget || _windGain != _windTarget;
            ApplyMix();
        }

        private void ApplyMix()
        {
            var nightAngle = _night01 * Mathf.PI * 0.5f;
            SetBedVolume(_day, _dayCue, _volume, Mathf.Cos(nightAngle));
            SetBedVolume(_night, _nightCue, _volume, Mathf.Sin(nightAngle));
            SetBedVolume(_wind, _windCue, _windVolume, _windGain);
            SetBedVolume(_city, _cityCue, _cityVolume, Mathf.Sin(_city01 * Mathf.PI * 0.5f));
        }

        private static void SetBedVolume(AudioSource bed, SfxCue cue, float controllerVolume, float gain)
        {
            if (bed != null) bed.volume = ResolveBedVolume(cue, controllerVolume, gain);
        }
    }
}
