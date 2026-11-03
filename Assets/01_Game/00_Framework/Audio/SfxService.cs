using UnityEngine;
using UnityEngine.Audio;
using Zombera.Core.Environment;
using Zombera.Interiors;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Zombera.Tests.Audio")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Zombera.Audio.Tests")]

namespace Zombera.Audio
{
    /// <summary>
    ///     Pooled 3D/2D one-shot and loop playback. Voices are created once in <see cref="Awake" />;
    ///     <see cref="Update" /> only walks active voices, so steady state allocates nothing.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Service")]
    public sealed class SfxService : MonoBehaviour
    {
        private const int VariantTableSize = 64;
        private const float ListenerResolveInterval = 1f;

        [SerializeField] private AudioMixerGroup _sfxGroup;
        [SerializeField] private AudioMixerGroup _ambientGroup;
        [SerializeField] private AudioMixerGroup _uiGroup;
        [SerializeField] [Min(1)] private int _voiceCount = 24;
        [SerializeField] [Min(0f)] private float _cullDistanceScale = 1f;
        [SerializeField] private Transform _listener;
        [SerializeField] private float _indoorOutsideGain = 0.5f;

        private readonly SfxCue[] _variantCues = new SfxCue[VariantTableSize];
        private readonly int[] _variantLast = new int[VariantTableSize];
        private AudioSource[] _sources;
        private SfxVoiceState[] _states;
        private int[] _voiceCueKeys;
        private int[] _voiceLoopHandles;
        private float[] _loopStartVolumes;
        private Transform[] _follow;
        private SfxVoiceGate _gate;
        private System.Random _random;
        private int _nextLoopHandle = 1;
        private float _nextListenerResolveTime;

        public static SfxService Instance { get; private set; }

        private void Awake()
        {
            for (var i = 0; i < _variantLast.Length; i++) _variantLast[i] = -1;
            _random = new System.Random();
            _gate = new SfxVoiceGate();
            _voiceCount = Mathf.Max(1, _voiceCount);
            _sources = new AudioSource[_voiceCount];
            _states = new SfxVoiceState[_voiceCount];
            _voiceCueKeys = new int[_voiceCount];
            _voiceLoopHandles = new int[_voiceCount];
            _loopStartVolumes = new float[_voiceCount];
            _follow = new Transform[_voiceCount];
            for (var i = 0; i < _voiceCount; i++) CreateVoice(i);
            if (_listener == null) ResolveListener();
            Debug.Log("[SfxService] Created " + _voiceCount + " pooled voices.");
        }

        private void OnEnable()
        {
            Instance = this;
        }

        private void OnDisable()
        {
            if (Instance == this) Instance = null;
        }

        private void CreateVoice(int index)
        {
            var child = new GameObject("SfxVoice_" + index.ToString("00"));
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            _sources[index] = source;
        }

        public bool Play(SfxCue cue, Vector3 position, string sourceTag)
        {
            return Play(cue, position, sourceTag, 1f);
        }

        /// <summary>
        ///     Plays a 3D one-shot with an extra multiplier on the cue's picked volume. The multiplier is
        ///     clamped to 0..1 so a caller can attenuate a cue (a graze reuses the hit cue at half volume)
        ///     but never amplify it past the authored level.
        /// </summary>
        public bool Play(SfxCue cue, Vector3 position, string sourceTag, float volumeScale)
        {
            if (cue == null || _sources == null) return false;
            if (IsCulled(cue, position)) return false;
            return PlayInternal(cue, position, sourceTag, false, null, 0, false, ClampVolumeScale(volumeScale));
        }

        /// <summary>Clamps a caller-supplied volume multiplier to Unity's 0..1 source range.</summary>
        public static float ClampVolumeScale(float volumeScale)
        {
            return Mathf.Clamp01(volumeScale);
        }

        /// <summary>
        ///     Unity's AudioSource.priority treats a LOWER number as more important, the inverse of the
        ///     cue/steal convention. 128 stays 128; the casing cues at 64 become 192.
        /// </summary>
        public static int UnityPriority(int cuePriority)
        {
            return Mathf.Clamp(256 - cuePriority, 0, 255);
        }

        public bool Play2D(SfxCue cue, string sourceTag)
        {
            if (cue == null || _sources == null) return false;
            return PlayInternal(cue, transform.position, sourceTag, true, null, 0, false, 1f);
        }

        public int StartLoop(SfxCue cue, Transform follow, string sourceTag)
        {
            if (cue == null || _sources == null) return 0;
            var position = follow != null ? follow.position : ResolveListenerPosition();
            if (IsCulled(cue, position)) return 0;
            var handle = _nextLoopHandle++;
            return PlayInternal(cue, position, sourceTag, false, follow, handle, true, 1f) ? handle : 0;
        }

        public void StopLoop(int handle)
        {
            if (handle == 0 || _sources == null) return;
            for (var i = 0; i < _sources.Length; i++)
            {
                if (!_states[i].Active || !_states[i].Loop || _voiceLoopHandles[i] != handle) continue;
                ReleaseVoice(i);
                return;
            }
        }

        /// <summary>
        ///     Retunes a live loop by handle without touching the clip or the voice: linear scan of the
        ///     active voices, no allocation. Volume is clamped to 0..1 and pitch to Unity's playable
        ///     range so a bad mapping can never silence or stall an engine.
        /// </summary>
        public bool SetLoopParams(int handle, float volume01, float pitch)
        {
            if (handle == 0 || _sources == null) return false;
            for (var i = 0; i < _sources.Length; i++)
            {
                if (!_states[i].Active || !_states[i].Loop || _voiceLoopHandles[i] != handle) continue;
                _sources[i].volume = Mathf.Clamp01(volume01);
                _sources[i].pitch = Mathf.Clamp(pitch, 0.01f, 3f);
                return true;
            }

            return false;
        }

        /// <summary>
        ///     The volume the loop's voice was given at StartLoop: the cue volume with its jitter and the
        ///     indoor gain applied, recorded per voice when that voice started. This is not the live voice
        ///     volume, which SetLoopParams can retune. Returns 0 for handle 0, an unknown handle, or a
        ///     voice that has already been released.
        /// </summary>
        public float GetLoopStartVolume(int handle)
        {
            if (handle == 0 || _states == null || _voiceLoopHandles == null || _loopStartVolumes == null)
            {
                return 0f;
            }

            for (var i = 0; i < _states.Length; i++)
            {
                if (!_states[i].Active || !_states[i].Loop || _voiceLoopHandles[i] != handle) continue;
                return _loopStartVolumes[i];
            }

            return 0f;
        }

        private bool PlayInternal(SfxCue cue, Vector3 position, string sourceTag, bool is2D,
            Transform follow, int handle, bool loop, float volumeScale)
        {
            var clip = cue.GetClip(PickVariant(cue));
            if (clip == null) return false;

            var now = Time.time;
            var cueKey = cue.GetInstanceID();
            if (!TryAdmit(_gate, _states, cue.Priority, cueKey, now, cue.MaxInstances, cue.MinIntervalSeconds,
                    out var voice))
            {
                return false;
            }

            if (_states[voice].Active) ReleaseVoice(voice);

            ConfigureSource(voice, cue, clip, position, is2D, loop, volumeScale);
            _states[voice].Active = true;
            _states[voice].Priority = cue.Priority;
            _states[voice].SqrDistance = is2D ? 0f : SqrDistanceToListener(position);
            _states[voice].StartTime = now;
            _states[voice].Loop = loop;
            _voiceCueKeys[voice] = cueKey;
            _voiceLoopHandles[voice] = handle;
            _follow[voice] = follow;
            SfxPlaybackLog.Shared.Record(now, cue.CueId, clip.name, position, sourceTag, volumeScale);
            return true;
        }

        /// <summary>
        ///     Orders admission exactly as <see cref="PlayInternal" /> does: select a voice first, then
        ///     acquire the per-cue gate. A refused request never touches the gate, so it cannot leak a slot.
        /// </summary>
        internal static bool TryAdmit(SfxVoiceGate gate, SfxVoiceState[] states, int requestPriority, int cueKey,
            float now, int maxInstances, float minInterval, out int voice)
        {
            voice = -1;
            if (gate == null || states == null) return false;
            var selected = SfxStealPolicy.Select(states, requestPriority);
            if (selected < 0) return false;
            if (!gate.TryAcquire(cueKey, now, maxInstances, minInterval)) return false;
            voice = selected;
            return true;
        }

        private void ConfigureSource(int voice, SfxCue cue, AudioClip clip, Vector3 position, bool is2D, bool loop,
            float volumeScale)
        {
            var source = _sources[voice];
            source.Stop();
            source.clip = clip;
            source.outputAudioMixerGroup = GroupFor(cue.Bus);
            source.volume = StartVolumeFor(voice, cue, position, is2D, volumeScale);
            source.pitch = ComputePitch(cue);
            source.spatialBlend = is2D ? 0f : cue.SpatialBlend;
            source.minDistance = cue.MinDistance;
            source.maxDistance = cue.MaxDistance;
            source.priority = UnityPriority(cue.Priority);
            source.loop = loop;
            source.transform.position = position;
            source.Play();
        }

        /// <summary>
        ///     Computes the volume a voice is given when it starts: the cue volume with jitter, the caller's
        ///     scale and the indoor gain. Records it per voice before SetLoopParams can retune the live
        ///     voice. Kept separate from the AudioSource write so the offline hook test can exercise the
        ///     computation and the record without constructing a Unity object.
        /// </summary>
        private float StartVolumeFor(int voice, SfxCue cue, Vector3 position, bool is2D, float volumeScale)
        {
            var volume = ComputeVolume(cue) * volumeScale * IndoorGainFor(cue, position, is2D);
            _loopStartVolumes[voice] = volume;
            return volume;
        }

        /// <summary>
        ///     Indoors, a positional one-shot made outside the focused house is scaled by the outside gain; 2D
        ///     cues and sources in the same house keep the authored volume. The house lookup runs only for a
        ///     positional cue played while inside, and the spatial-index query does not allocate.
        /// </summary>
        private float IndoorGainFor(SfxCue cue, Vector3 position, bool is2D)
        {
            if (is2D || cue.SpatialBlend <= 0f) return 1f;
            if (!GameEnvironment.InteriorFocusInside) return 1f;

            var sourceHouseId = HouseRegistry.TryGetHouseAt(position, out var house)
                ? house.Id
                : SfxIndoorGain.OutsideHouseId;
            return SfxIndoorGain.For(GameEnvironment.InteriorFocusHouseId, sourceHouseId, true, _indoorOutsideGain);
        }

        private void Update()
        {
            if (_sources == null) return;
            if (_listener == null && Time.time >= _nextListenerResolveTime)
            {
                ResolveListener();
                _nextListenerResolveTime = Time.time + ListenerResolveInterval;
            }

            for (var i = 0; i < _sources.Length; i++)
            {
                if (!_states[i].Active) continue;
                if (_states[i].Loop)
                {
                    var follow = _follow[i];
                    if (follow != null) _sources[i].transform.position = follow.position;
                    continue;
                }

                if (!_sources[i].isPlaying) ReleaseVoice(i);
            }
        }

        private void ReleaseVoice(int voice)
        {
            if (!_states[voice].Active) return;
            _gate.Release(_voiceCueKeys[voice]);
            if (_sources != null && _sources[voice] != null) _sources[voice].Stop();
            _states[voice].Active = false;
            _states[voice].Loop = false;
            _follow[voice] = null;
            _voiceLoopHandles[voice] = 0;
            _loopStartVolumes[voice] = 0f;
        }

        private int PickVariant(SfxCue cue)
        {
            var count = cue.ClipCount;
            if (count <= 1) return count == 1 ? 0 : -1;
            for (var i = 0; i < VariantTableSize; i++)
            {
                if (_variantCues[i] == cue)
                {
                    _variantLast[i] = SfxVariantPicker.SelectNext(count, _variantLast[i], _random);
                    return _variantLast[i];
                }

                if (_variantCues[i] != null) continue;
                _variantCues[i] = cue;
                _variantLast[i] = SfxVariantPicker.SelectNext(count, -1, _random);
                return _variantLast[i];
            }

            return SfxVariantPicker.SelectNext(count, -1, _random);
        }

        private float ComputeVolume(SfxCue cue)
        {
            var jitter = ((float)_random.NextDouble() * 2f - 1f) * cue.VolumeJitter;
            return Mathf.Clamp01(cue.Volume * (1f + jitter));
        }

        private static float ComputePitch(SfxCue cue)
        {
            var min = Mathf.Min(cue.PitchMin, cue.PitchMax);
            var max = Mathf.Max(cue.PitchMin, cue.PitchMax);
            return min == max ? min : Random.Range(min, max);
        }

        private AudioMixerGroup GroupFor(SfxBus bus)
        {
            switch (bus)
            {
                case SfxBus.Ambient: return _ambientGroup;
                case SfxBus.Ui: return _uiGroup;
                default: return _sfxGroup;
            }
        }

        private bool IsCulled(SfxCue cue, Vector3 position)
        {
            if (_listener == null) return false;
            var maxDistance = cue.MaxDistance * Mathf.Max(0.01f, _cullDistanceScale);
            return SqrDistanceToListener(position) > maxDistance * maxDistance;
        }

        private float SqrDistanceToListener(Vector3 position)
        {
            if (_listener == null) return 0f;
            return (position - _listener.position).sqrMagnitude;
        }

        private Vector3 ResolveListenerPosition()
        {
            if (_listener != null) return _listener.position;
            return transform.position;
        }

        private void ResolveListener()
        {
            var listener = FindFirstObjectByType<AudioListener>();
            _listener = listener != null ? listener.transform : null;
        }
    }
}
