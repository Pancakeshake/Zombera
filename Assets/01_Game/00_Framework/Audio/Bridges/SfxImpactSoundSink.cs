// Scope: IImpactSoundSink implementation that turns the VFX matrix's cue id into an existing bullet-impact voice.
using System;
using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Audio
{
    /// <summary>
    ///     Plain C# sink owned by <see cref="SfxGameplayBridge" />. The id mapping lives in
    ///     <see cref="SfxImpactCueMap" />; a mapped cue goes to this frame's <see cref="SfxImpactVoice" />, and an
    ///     unmapped id is logged once. The unknown-id set is a fixed array, so repeated unknown ids cannot grow
    ///     memory: the first <see cref="UnknownLogCapacity" /> distinct ids are logged, later ones are silent.
    /// </summary>
    public sealed class SfxImpactSoundSink : IImpactSoundSink
    {
        public const int UnknownLogCapacity = 8;

        private readonly SfxImpactVoice _voice;
        private readonly Action<string> _log;
        private readonly string[] _unknown = new string[UnknownLogCapacity];
        private int _unknownCount;

        public SfxImpactSoundSink(SfxImpactVoice voice, Action<string> log)
        {
            _voice = voice;
            _log = log;
        }

        public void PlayImpactSound(string cueId, Vector3 point)
        {
            var kind = SfxImpactCueMap.Map(cueId);
            if (kind != SfxCueKind.None)
            {
                _voice.SinkImpact(kind, point);
                return;
            }

            if (string.IsNullOrEmpty(cueId) || SfxImpactCueMap.IsKnownSilent(cueId)) return;
            if (_log == null || !ShouldLog(cueId)) return;
            _log("Unmapped VFX impact cue id: " + cueId);
        }

        private bool ShouldLog(string cueId)
        {
            for (var i = 0; i < _unknownCount; i++)
            {
                if (string.Equals(_unknown[i], cueId, StringComparison.Ordinal)) return false;
            }

            if (_unknownCount == UnknownLogCapacity) return false;
            _unknown[_unknownCount++] = cueId;
            return true;
        }
    }
}
