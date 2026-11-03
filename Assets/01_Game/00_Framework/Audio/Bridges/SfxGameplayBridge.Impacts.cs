// Scope: owns the VFX impact sink and the per-frame one-voice impact buffer.

#region

using UnityEngine;
using Zombera.Vfx;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: registers <see cref="SfxImpactSoundSink" /> with
    ///     <see cref="VfxService" /> while enabled, buffers <c>WeaponHitEvent</c> impacts for the end-of-frame
    ///     flush, and plays the surface cue the VFX sink reports. On disable it clears only its own sink, so a
    ///     later owner installed over it survives.
    /// </summary>
    public sealed partial class SfxGameplayBridge : ISfxImpactPlayback
    {
        private SfxImpactVoice _impactVoice;
        private SfxImpactSoundSink _impactSink;

        private SfxImpactVoice ImpactVoice => _impactVoice ??= new SfxImpactVoice(this);

        private void RegisterImpactSink()
        {
            _impactVoice ??= new SfxImpactVoice(this);
            _impactSink ??= new SfxImpactSoundSink(_impactVoice, LogUnmappedImpactCue);
            VfxService.SetSoundSink(_impactSink);
        }

        private void UnregisterImpactSink()
        {
            if (_impactSink != null && ReferenceEquals(VfxService.SoundSink, _impactSink))
                VfxService.SetSoundSink(null);
            _impactVoice?.Clear();
        }

        /// <summary>Called once at the end of the bridge's <c>LateUpdate</c>.</summary>
        private void FlushPendingImpacts()
        {
            _impactVoice?.Flush();
        }

        void ISfxImpactPlayback.PlayImpactCue(SfxCueKind kind, Vector3 position)
        {
            Play(kind, position, WeaponTag(kind));
        }

        private static void LogUnmappedImpactCue(string message)
        {
            Debug.LogWarning("[Sfx] " + message);
        }
    }
}
