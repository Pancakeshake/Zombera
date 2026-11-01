using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     Pure indoor/outdoor volume rule. Indoors, a positional source in the focused house is unchanged;
    ///     a source outside it (or in another house) is scaled by <c>outsideGain</c>; 2D cues never scale.
    /// </summary>
    public static class SfxIndoorGain
    {
        /// <summary>House id used when a source is not inside any registered house.</summary>
        public const int OutsideHouseId = 0;

        public static float For(int listenerHouseId, int sourceHouseId, bool is3D, float outsideGain)
        {
            if (!is3D) return 1f;
            if (listenerHouseId <= OutsideHouseId) return 1f;
            if (sourceHouseId == listenerHouseId) return 1f;
            return Mathf.Clamp01(outsideGain);
        }
    }
}
