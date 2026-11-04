// Scope: probe-only synthetic driving input that DrivableVehicle ORs with the real keyboard.
using UnityEngine;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     Cross-call input seam for play-mode probes: the vehicle host adds these values to the keyboard. Nothing
    ///     in shipped gameplay sets them, and SubsystemRegistration clears them so a domain reload cannot leave a
    ///     probe's throttle latched on.
    /// </summary>
    public static class VehicleSyntheticInput
    {
        public static bool Enabled;
        public static float Throttle;
        public static float Steer;
        public static bool Handbrake;

        /// <summary>Held repair key, so a probe can start the hold action without owning the keyboard.</summary>
        public static bool RepairHeld;

        /// <summary>Held armour-fit key, so a probe can start that hold action without owning the keyboard.</summary>
        public static bool FitArmourHeld;

        /// <summary>Consumed once by the vehicle host so one probe call produces exactly one horn press.</summary>
        public static bool HornRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            Clear();
        }

        /// <summary>Forgets every synthetic value; the next frame reads the real keyboard only.</summary>
        public static void Clear()
        {
            Enabled = false;
            Throttle = 0f;
            Steer = 0f;
            Handbrake = false;
            RepairHeld = false;
            FitArmourHeld = false;
            HornRequested = false;
        }

        /// <summary>True exactly once after <see cref="HornRequested" /> is set.</summary>
        public static bool ConsumeHorn()
        {
            if (!HornRequested) return false;

            HornRequested = false;
            return true;
        }
    }
}
