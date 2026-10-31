// Scope: probe-only synthetic riding input that RideableHorse ORs with the real keyboard.
using UnityEngine;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Cross-call input seam for play-mode probes: the horse adds these values to the keyboard. Nothing in
    ///     shipped gameplay sets them, and SubsystemRegistration clears them so a domain reload cannot leave a
    ///     probe's gait or steer latched on. Gait presses are consumed once each, like the vehicle horn.
    /// </summary>
    public static class RidingSyntheticInput
    {
        public static bool Enabled;
        public static float Steer;
        public static int GaitUpPresses;
        public static int GaitDownPresses;

        /// <summary>Consumed once by the horse tick so one probe call produces exactly one hard halt.</summary>
        public static bool HardHaltRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            Clear();
        }

        /// <summary>Forgets every synthetic value; the next frame reads the real keyboard only.</summary>
        public static void Clear()
        {
            Enabled = false;
            Steer = 0f;
            GaitUpPresses = 0;
            GaitDownPresses = 0;
            HardHaltRequested = false;
        }

        /// <summary>True once per queued gait-up press.</summary>
        public static bool ConsumeGaitUp()
        {
            if (GaitUpPresses <= 0) return false;

            GaitUpPresses--;
            return true;
        }

        /// <summary>True once per queued gait-down press.</summary>
        public static bool ConsumeGaitDown()
        {
            if (GaitDownPresses <= 0) return false;

            GaitDownPresses--;
            return true;
        }

        /// <summary>True exactly once after <see cref="HardHaltRequested" /> is set.</summary>
        public static bool ConsumeHardHalt()
        {
            if (!HardHaltRequested) return false;

            HardHaltRequested = false;
            return true;
        }
    }
}
