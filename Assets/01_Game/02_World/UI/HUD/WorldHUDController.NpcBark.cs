using UnityEngine;

namespace Zombera.UI
{
    /// <summary>
    ///     Ambient NPC barks share the existing pooled world-space popup label. This is the same
    ///     projection/expiry path as damage text; only the style and the caller differ.
    /// </summary>
    public sealed partial class WorldHUDController
    {
        private const float NpcBarkHeightMeters = 2.05f;
        private const float NpcBarkLifetimeSeconds = 2.2f;
        private const float NpcBarkRisePixels = 18f;
        private const float NpcBarkFontSize = 17f;
        private static readonly Vector2 NpcBarkJitter = new(6f, 2f);
        private static readonly Color NpcBarkColor = new(0.94f, 0.92f, 0.82f, 1f);

        /// <summary>Shows one short ambient line above a crowd body. No pool or text asset is created here.</summary>
        public void ShowNpcBark(string text, Transform target)
        {
            var settings = SettingsV2.GameSettings.Current;
            if (settings != null && settings.Subtitles == 0) return;

            ShowPopupText(text, target, NpcBarkHeightMeters, NpcBarkLifetimeSeconds, NpcBarkRisePixels,
                NpcBarkJitter, NpcBarkFontSize, NpcBarkColor);
        }
    }
}
