// Scope: hoof-loop pitch/volume by speed, neigh on mount and hurt, and an occasional idle snort.
using UnityEngine;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Owns two 3D <see cref="AudioSource" />s on the horse, routed the same way as the player vehicle's
    ///     audio: a looping source follows the body and is retuned from speed, while one-shot sources play at
    ///     the body. Clips are serialized so the placeholder prefab builder can wire them by file name.
    /// </summary>
    [RequireComponent(typeof(RideableHorse))]
    public sealed class HorseAudio : MonoBehaviour
    {
        private const float MinMovingSpeed = 0.05f;
        private const float TopSpeed = 13f;
        private const float IdleSnortMinSeconds = 8f;
        private const float IdleSnortMaxSeconds = 20f;
        private const float OneShotVolume = 0.85f;
        private const float HurtNeighCooldownSeconds = 2f;

        [Header("Clips")]
        [SerializeField] private AudioClip _footfallClip;
        [SerializeField] private AudioClip _neighClip;
        [SerializeField] private AudioClip _snortClip;

        [Header("Footfall")]
        [SerializeField] private float _walkPitch = 0.85f;
        [SerializeField] private float _gallopPitch = 1.55f;
        [SerializeField] private float _walkVolume = 0.22f;
        [SerializeField] private float _gallopVolume = 0.7f;

        private RideableHorse _horse;
        private AudioSource _footfall;
        private AudioSource _oneShot;
        private float _nextSnortAt;
        private float _nextHurtNeighAt;

        private void Awake()
        {
            _horse = GetComponent<RideableHorse>();
            _footfall = CreateSource("HorseFootfall", true);
            _oneShot = CreateSource("HorseOneShot", false);
            ScheduleSnort();
        }

        private void OnEnable()
        {
            if (_horse == null) _horse = GetComponent<RideableHorse>();
            if (_horse == null) return;

            _horse.Mounted += OnMounted;
            _horse.Damaged += OnDamaged;
        }

        private void OnDisable()
        {
            if (_horse == null) return;

            _horse.Mounted -= OnMounted;
            _horse.Damaged -= OnDamaged;
            StopFootfall();
        }

        private void Update()
        {
            var horse = _horse;
            if (horse == null || _footfall == null) return;
            if (horse.Rider == null || horse.IsDead)
            {
                StopFootfall();
                return;
            }

            var speed = horse.Speed;
            if (speed > MinMovingSpeed)
            {
                ApplyFootfall(speed);
                return;
            }

            StopFootfall();
            if (Time.time < _nextSnortAt) return;

            PlayOneShot(_snortClip);
            ScheduleSnort();
        }

        private void ApplyFootfall(float speed)
        {
            if (_footfallClip == null) return;

            if (!_footfall.isPlaying)
            {
                _footfall.clip = _footfallClip;
                _footfall.Play();
            }

            var t = Mathf.Clamp01(speed / TopSpeed);
            _footfall.pitch = Mathf.Lerp(_walkPitch, _gallopPitch, t);
            _footfall.volume = Mathf.Lerp(_walkVolume, _gallopVolume, t);
        }

        private void OnMounted()
        {
            PlayOneShot(_neighClip);
        }

        private void OnDamaged(float amount)
        {
            if (amount <= 0f || Time.time < _nextHurtNeighAt) return;

            _nextHurtNeighAt = Time.time + HurtNeighCooldownSeconds;
            PlayOneShot(_neighClip);
        }

        private void PlayOneShot(AudioClip clip)
        {
            if (clip == null || _oneShot == null) return;

            _oneShot.Stop();
            _oneShot.clip = clip;
            _oneShot.pitch = Random.Range(0.95f, 1.05f);
            _oneShot.volume = OneShotVolume;
            _oneShot.Play();
        }

        private void StopFootfall()
        {
            if (_footfall != null && _footfall.isPlaying) _footfall.Stop();
        }

        private void ScheduleSnort()
        {
            _nextSnortAt = Time.time + Random.Range(IdleSnortMinSeconds, IdleSnortMaxSeconds);
        }

        private AudioSource CreateSource(string sourceName, bool loop)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 1f;
            source.minDistance = 3f;
            source.maxDistance = 40f;
            source.rolloffMode = AudioRolloffMode.Linear;
            return source;
        }
    }
}
