using System;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     Process-wide VFX quality switches, pushed by the settings UI. The director reads these instead of
    ///     reflecting into game settings.
    /// </summary>
    public static class VfxQualityState
    {
        private static int _goreLevel;
        private static int _qualityTier;

        /// <summary>0 = off, 1 = reduced, 2 = full gore.</summary>
        public static int GoreLevel
        {
            get => _goreLevel;
            set => _goreLevel = value < 0 ? 0 : value > 2 ? 2 : value;
        }

        /// <summary>0 = low, 1 = default, 2 = high.</summary>
        public static int QualityTier
        {
            get => _qualityTier;
            set => _qualityTier = value < 0 ? 0 : value > 2 ? 2 : value;
        }

        public static bool HeatHazeEnabled { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSubsystemRegistration()
        {
            _goreLevel = 0;
            _qualityTier = 1;
            HeatHazeEnabled = false;
        }
    }
}
