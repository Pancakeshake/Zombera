// Scope: F1b-1 world fire - the live SfxService loop adapter behind IFireAudioPort.
using System;
using UnityEngine;
using Zombera.Audio;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Maps a fire tier onto one of the authored fire loop cues and forwards the loop handle to the
    ///     live <see cref="SfxService" />. A missing service, library, cue or loop returns 0, and a loop
    ///     whose recorded start volume is already 0 is treated as gone instead of being retuned.
    /// </summary>
    public sealed class FireSfxAdapter : IFireAudioPort
    {
        private const int TierCount = 4;
        private const string SourceTag = "fire";
        private const float LibrarySearchInterval = 5f;

        private static readonly IFireSfxService LiveService = new SfxServiceBridge();
        private static readonly Func<float> LiveClock = () => Time.unscaledTime;

        private static readonly Func<SfxCueLibrary[]> LiveLibraryFinder =
            () => Resources.FindObjectsOfTypeAll<SfxCueLibrary>();

        private readonly IFireSfxService _service;
        private readonly SfxCue[] _cues = new SfxCue[TierCount];
        private readonly bool[] _cueResolved = new bool[TierCount];
        private readonly bool _searchLibrary;
        private readonly Func<float> _clock;
        private readonly Func<SfxCueLibrary[]> _findLibraries;

        private SfxCueLibrary _library;
        private float _nextLibrarySearchTime;

        public FireSfxAdapter() : this(LiveService, null, true, LiveClock, LiveLibraryFinder)
        {
        }

        internal FireSfxAdapter(IFireSfxService service, SfxCueLibrary library) : this(service, library, false, null, null)
        {
        }

        internal FireSfxAdapter(
            IFireSfxService service,
            SfxCueLibrary library,
            Func<float> clock,
            Func<SfxCueLibrary[]> findLibraries)
            : this(service, library, true, clock, findLibraries)
        {
        }

        private FireSfxAdapter(
            IFireSfxService service,
            SfxCueLibrary library,
            bool searchLibrary,
            Func<float> clock,
            Func<SfxCueLibrary[]> findLibraries)
        {
            _service = service;
            _library = library;
            _searchLibrary = searchLibrary;
            _clock = clock;
            _findLibraries = findLibraries;
        }

        public int StartLoop(FireTier tier, Transform follow)
        {
            if (_service == null) return 0;

            var cue = ResolveCue(tier);
            if (cue == null) return 0;

            return _service.StartLoop(cue, follow, SourceTag);
        }

        public void SetLoop(int h, float volume01)
        {
            if (_service == null || h == 0) return;

            var startVolume = _service.GetLoopStartVolume(h);
            if (startVolume <= 0f) return;

            _service.SetLoopParams(h, startVolume * volume01, 1f);
        }

        public void StopLoop(int h)
        {
            if (_service == null || h == 0) return;

            _service.StopLoop(h);
        }

        private SfxCue ResolveCue(FireTier tier)
        {
            var index = (int)tier;
            if ((uint)index >= TierCount) return null;
            if (_cueResolved[index]) return _cues[index];

            var cue = ResolveLibraryCue(tier);
            if (cue == null) return null;

            _cues[index] = cue;
            _cueResolved[index] = true;
            return cue;
        }

        private SfxCue ResolveLibraryCue(FireTier tier)
        {
            var library = ResolveLibrary();
            if (library == null) return null;

            switch (tier)
            {
                case FireTier.Small:
                case FireTier.Floor: return library.FireSmall;
                case FireTier.Medium: return library.FireMedium;
                case FireTier.Big: return library.FireBig;
                default: return null;
            }
        }

        private SfxCueLibrary ResolveLibrary()
        {
            if (_library != null) return _library;

            // A destroyed cached library compares equal to null; drop the stale reference so the
            // retry below can resolve a replacement.
            _library = null;

            if (!_searchLibrary) return null;

            var now = _clock != null ? _clock() : Time.unscaledTime;
            if (now < _nextLibrarySearchTime) return null;

            _nextLibrarySearchTime = now + LibrarySearchInterval;
            var libraries = _findLibraries != null ? _findLibraries() : null;
            if (libraries == null) return null;

            for (var i = 0; i < libraries.Length; i++)
            {
                var candidate = libraries[i];
                if (!HasFireCues(candidate)) continue;

                _library = candidate;
                return candidate;
            }

            return null;
        }

        private static bool HasFireCues(SfxCueLibrary library)
        {
            return library != null
                   && library.FireSmall != null
                   && library.FireMedium != null
                   && library.FireBig != null;
        }

        internal interface IFireSfxService
        {
            int StartLoop(SfxCue cue, Transform follow, string sourceTag);

            void SetLoopParams(int handle, float volume01, float pitch);

            float GetLoopStartVolume(int handle);

            void StopLoop(int handle);
        }

        private sealed class SfxServiceBridge : IFireSfxService
        {
            public int StartLoop(SfxCue cue, Transform follow, string sourceTag)
            {
                var service = SfxService.Instance;
                return service != null ? service.StartLoop(cue, follow, sourceTag) : 0;
            }

            public void SetLoopParams(int handle, float volume01, float pitch)
            {
                SfxService.Instance?.SetLoopParams(handle, volume01, pitch);
            }

            public float GetLoopStartVolume(int handle)
            {
                var service = SfxService.Instance;
                return service != null ? service.GetLoopStartVolume(handle) : 0f;
            }

            public void StopLoop(int handle)
            {
                SfxService.Instance?.StopLoop(handle);
            }
        }
    }
}
