using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     Authored description of one sound: its bus, variants and per-instance playback limits.
    ///     Content is produced by <c>Zombera.Editor.Audio.SfxContentBuilder</c>.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Audio/Sfx Cue", fileName = "SfxCue")]
    public sealed class SfxCue : ScriptableObject
    {
        [SerializeField] private string _cueId = string.Empty;
        [SerializeField] private AudioClip[] _clips = new AudioClip[0];
        [SerializeField] private SfxBus _bus = SfxBus.Sfx;
        [SerializeField] [Range(0f, 1f)] private float _volume = 1f;
        [SerializeField] [Range(0f, 0.5f)] private float _volumeJitter = 0.1f;
        [SerializeField] private float _pitchMin = 0.95f;
        [SerializeField] private float _pitchMax = 1.05f;
        [SerializeField] [Range(0f, 1f)] private float _spatialBlend = 1f;
        [SerializeField] private float _minDistance = 2f;
        [SerializeField] private float _maxDistance = 40f;
        [SerializeField] [Min(1)] private int _maxInstances = 4;
        [SerializeField] [Min(0f)] private float _minIntervalSeconds = 0.05f;
        [SerializeField] [Range(0, 255)] private int _priority = 128;
        [SerializeField] private bool _loop;

        public string CueId => _cueId;
        public int ClipCount => _clips != null ? _clips.Length : 0;
        public SfxBus Bus => _bus;
        public float Volume => _volume;
        public float VolumeJitter => _volumeJitter;
        public float PitchMin => _pitchMin;
        public float PitchMax => _pitchMax;
        public float SpatialBlend => _spatialBlend;
        public float MinDistance => _minDistance;
        public float MaxDistance => _maxDistance;
        public int MaxInstances => _maxInstances;
        public float MinIntervalSeconds => _minIntervalSeconds;
        public int Priority => _priority;
        public bool Loop => _loop;

        public AudioClip GetClip(int index)
        {
            if (_clips == null || index < 0 || index >= _clips.Length) return null;
            return _clips[index];
        }
    }
}
