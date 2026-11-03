// Scope: F1a world fire - the four-loop nearest-fire audio selection and volume tracking.
using UnityEngine;

namespace Zombera.World.Fire
{
    public sealed partial class FireDirector
    {
        private const int MaxFireAudioLoops = 4;
        private const float FireAudioRangeMeters = 30f;

        private readonly FireSource[] _audioSources = new FireSource[MaxFireAudioLoops];
        private readonly FireSource[] _audioPick = new FireSource[MaxFireAudioLoops];
        private readonly float[] _audioPickDistances = new float[MaxFireAudioLoops];

        private int _audioCount;
        private int _audioPickCount;

        private void SelectAudioSources()
        {
            _audioPickCount = 0;
            var cameraPosition = ResolveCameraPosition();

            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null || !source.IsLit) continue;

                var distance = Vector3.Distance(cameraPosition, source.transform.position);
                if (distance > FireAudioRangeMeters) continue;

                InsertAudioPick(source, distance);
            }

            if (!SameAudioSet())
            {
                StopDroppedAudioLoops();
                StartNewAudioLoops();
                CopyPickToCurrent();
            }

            UpdateAudioVolumes();
        }

        private void InsertAudioPick(FireSource source, float distance)
        {
            if (_audioPickCount < MaxFireAudioLoops)
            {
                InsertAudioAt(_audioPickCount, source, distance);
                _audioPickCount++;
                return;
            }

            if (distance >= _audioPickDistances[MaxFireAudioLoops - 1]) return;

            InsertAudioAt(MaxFireAudioLoops - 1, source, distance);
        }

        private void InsertAudioAt(int startIndex, FireSource source, float distance)
        {
            var index = startIndex;
            while (index > 0 && _audioPickDistances[index - 1] > distance)
            {
                _audioPick[index] = _audioPick[index - 1];
                _audioPickDistances[index] = _audioPickDistances[index - 1];
                index--;
            }

            _audioPick[index] = source;
            _audioPickDistances[index] = distance;
        }

        private bool SameAudioSet()
        {
            if (_audioPickCount != _audioCount) return false;

            for (var i = 0; i < _audioCount; i++)
            {
                if (!ReferenceEquals(_audioSources[i], _audioPick[i])) return false;
            }

            return true;
        }

        private void StopDroppedAudioLoops()
        {
            for (var i = 0; i < _audioCount; i++)
            {
                var source = _audioSources[i];
                if (source == null) continue;
                if (IsAudioPicked(source)) continue;

                source.StopAudioLoop();
            }
        }

        private bool IsAudioPicked(FireSource source)
        {
            for (var i = 0; i < _audioPickCount; i++)
            {
                if (ReferenceEquals(_audioPick[i], source)) return true;
            }

            return false;
        }

        private void StartNewAudioLoops()
        {
            for (var i = 0; i < _audioPickCount; i++)
            {
                var source = _audioPick[i];
                if (source == null || source.HasAudioLoop) continue;

                source.StartAudioLoop();
            }
        }

        private void CopyPickToCurrent()
        {
            for (var i = 0; i < MaxFireAudioLoops; i++)
            {
                _audioSources[i] = i < _audioPickCount ? _audioPick[i] : null;
                _audioPick[i] = null;
                _audioPickDistances[i] = 0f;
            }

            _audioCount = _audioPickCount;
        }

        private void UpdateAudioVolumes()
        {
            for (var i = 0; i < _audioCount; i++)
            {
                var source = _audioSources[i];
                if (source == null) continue;

                source.SetAudioVolume(source.Intensity01);
            }
        }

        private void ClearAudioSelection()
        {
            for (var i = 0; i < _audioCount; i++)
            {
                var source = _audioSources[i];
                if (source == null) continue;

                source.StopAudioLoop();
            }

            for (var i = 0; i < MaxFireAudioLoops; i++)
            {
                _audioSources[i] = null;
                _audioPick[i] = null;
                _audioPickDistances[i] = 0f;
            }

            _audioCount = 0;
            _audioPickCount = 0;
        }

        /// <summary>Stops a source that just unregistered and forgets it in both selection buffers.</summary>
        private void DropAudioSource(FireSource source)
        {
            source.StopAudioLoop();

            for (var i = _audioCount - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(_audioSources[i], source)) continue;

                _audioSources[i] = _audioSources[_audioCount - 1];
                _audioSources[_audioCount - 1] = null;
                _audioCount--;
            }

            for (var i = _audioPickCount - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(_audioPick[i], source)) continue;

                var last = _audioPickCount - 1;
                _audioPick[i] = _audioPick[last];
                _audioPickDistances[i] = _audioPickDistances[last];
                _audioPick[last] = null;
                _audioPickDistances[last] = 0f;
                _audioPickCount = last;
            }
        }
    }
}
