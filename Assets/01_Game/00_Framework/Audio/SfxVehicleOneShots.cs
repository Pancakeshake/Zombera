using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     Event-only surface for player-vehicle one-shots. The driving code lives in assemblies that reference
    ///     Zombera.Audio, so it raises a request here and the vehicle tracker (Bridges) plays it. Publishing is
    ///     allocation-free; the static events are cleared at subsystem registration.
    /// </summary>
    public static class SfxVehicleOneShots
    {
        public static event System.Action<Vector3> HornRequested;
        public static event System.Action<Vector3, float> CrashRequested;

        public static void PlayHorn(Vector3 position)
        {
            HornRequested?.Invoke(position);
        }

        /// <summary>Raises a crash request with the intensity clamped to 0..1; zero means no audible crash.</summary>
        public static void PlayCrash(Vector3 position, float intensity01)
        {
            CrashRequested?.Invoke(position, Mathf.Clamp01(intensity01));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            HornRequested = null;
            CrashRequested = null;
        }
    }
}
