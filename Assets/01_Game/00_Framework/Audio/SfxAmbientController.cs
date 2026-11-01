using UnityEngine;
using UnityEngine.Audio;

namespace Zombera.Audio
{
    /// <summary>
    ///     Day/night/wind ambient beds on the Ambient bus. One equal-power crossfade at a time; the
    ///     fade advances only while one is running. Each bed plays the first clip of its cue.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Ambient Controller")]
    public class SfxAmbientController : MonoBehaviour
    {
        // Ambience is off by the user's choice; the clips stay on disk for whenever it is asked for again.
        [SerializeField] private bool _bedsEnabled;
        [SerializeField] private SfxCue _dayCue;
        [SerializeField] private SfxCue _nightCue;
        [SerializeField] private SfxCue _windCue;
        [SerializeField] private AudioMixerGroup _ambientGroup;
        [SerializeField] [Range(0f, 1f)] private float _volume = 0.7f;
        [SerializeField] [Range(0f, 1f)] private float _windVolume = 0.35f;
        [SerializeField] [Min(0.01f)] private float _crossfadeSeconds = 6f;

        private AudioSource _day;
        private AudioSource _night;
        private AudioSource _wind;
        private float _fade01;
        private float _fadeTarget;
        private bool _fading;

        public bool IsNight => _fadeTarget >= 0.5f;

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

        private void Awake()
        {
            if (!_bedsEnabled) return;
            _day = CreateBed("AmbientDay", _dayCue);
            _night = CreateBed("AmbientNight", _nightCue);
            _wind = CreateBed("AmbientWind", _windCue);
            if (_wind != null) _wind.volume = ResolveBedVolume(_windCue, _windVolume, 1f);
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
        public void SetNight(bool night)
        {
            var target = night ? 1f : 0f;
            if (!_fading && Mathf.Approximately(_fadeTarget, target)) return;
            _fadeTarget = target;
            _fading = true;
        }

        private void Update()
        {
            if (!_fading) return;
            var step = Time.unscaledDeltaTime / Mathf.Max(0.01f, _crossfadeSeconds);
            _fade01 = Mathf.MoveTowards(_fade01, _fadeTarget, step);
            if (Mathf.Approximately(_fade01, _fadeTarget))
            {
                _fade01 = _fadeTarget;
                _fading = false;
            }

            ApplyMix();
        }

        private void ApplyMix()
        {
            var angle = _fade01 * Mathf.PI * 0.5f;
            if (_day != null) _day.volume = ResolveBedVolume(_dayCue, _volume, Mathf.Cos(angle));
            if (_night != null) _night.volume = ResolveBedVolume(_nightCue, _volume, Mathf.Sin(angle));
        }
    }
}
