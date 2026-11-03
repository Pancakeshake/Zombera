using UnityEngine;
using Zombera.UI.SettingsV2;

namespace Zombera.Vfx.Bridges
{
    public sealed partial class VfxGameplayBridge
    {
        /// <summary>
        ///     Reads <see cref="GameSettings.Current" /> on unscaled time in every state, including the menu, and pushes
        ///     only when the clamped value changed. This is a value push, not a world system.
        /// </summary>
        private void PushGoreIfDue(float now)
        {
            if (now < _nextGorePush) return;
            _nextGorePush = now + GorePushInterval;
            PushGore();
        }

        private void PushGore()
        {
            var settings = GameSettings.Current;
            var level = VfxGoreSettingsRule.LevelFor(
                settings != null,
                settings != null ? settings.BloodAndGore : 0,
                GameSettings.DefaultBloodAndGore);

            if (level == _lastGoreLevel) return;
            _lastGoreLevel = level;
            VfxQualityState.GoreLevel = level;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _devGorePushes++;
#endif
        }
    }
}
