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
        private static bool _spawningEnabled = true;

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

        /// <summary>
        ///     Master spawn switch for the built-player VFX A/B harness. False makes the director admit no new visual
        ///     effects (impacts, decals, ripples, one-shots and long-lived handles); gameplay, audio and the scene's
        ///     existing objects are untouched. Defaults true, so a normal run is unaffected.
        /// </summary>
        public static bool SpawningEnabled
        {
            get => _spawningEnabled;
            set => _spawningEnabled = value;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSubsystemRegistration()
        {
            _goreLevel = 0;
            _qualityTier = 1;
            _spawningEnabled = true;
            HeatHazeEnabled = false;
        }
    }
}
