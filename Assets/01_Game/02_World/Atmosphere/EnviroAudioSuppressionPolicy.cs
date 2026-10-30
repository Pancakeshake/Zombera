// EnviroAudioSuppressionPolicy.cs
// Unity-free retry decision for EnviroWeatherCycleController's audio suppression.
//
// Why it exists: EnviroManager.Start -> StartModules replaces Audio with a runtime clone
// (EnviroManagerBase.cs:308), but script order is not guaranteed. Until that clone exists the
// controller sees the persistent configuration sub-asset (EnviroManagerBase.cs:488) and must not
// touch it. A persistence skip therefore retries on the next frame; a missing manager keeps the
// existing rescan cadence because EnviroManager.instance performs a scene Find.
//
// No UnityEngine dependency: this file is compiled by the offline mute test project as well.

namespace Zombera.Environment
{
    /// <summary>
    /// Decides when the next Enviro audio suppression attempt should run.
    /// </summary>
    public static class EnviroAudioSuppressionPolicy
    {
        /// <summary>
        /// Returns the delay before the next attempt. Zero means "retry on the next frame".
        /// </summary>
        /// <param name="skippedPersistent">The module was a persistent asset and was not written.</param>
        /// <param name="alreadySuppressed">The runtime audio module has been muted at least once.</param>
        /// <param name="keepSuppressing">The optional keep-alive rescan is enabled.</param>
        /// <param name="rescanIntervalSeconds">The configured rescan interval.</param>
        public static float ResolveNextDelaySeconds(
            bool skippedPersistent,
            bool alreadySuppressed,
            bool keepSuppressing,
            float rescanIntervalSeconds)
        {
            var cadence = rescanIntervalSeconds > 0f ? rescanIntervalSeconds : 0f;

            // Persistent Audio module: StartModules has not cloned it yet. Retry next frame,
            // even with keep-alive rescans disabled, until the clone has been muted once.
            if (skippedPersistent)
                return 0f;

            // Already muted: use the existing rescan cadence when keep-alive is enabled.
            if (alreadySuppressed)
                return keepSuppressing ? cadence : 0f;

            // Manager (or module) missing: keep today's cadence instead of a per-frame scene Find.
            return cadence;
        }
    }
}
