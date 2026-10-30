// Dry-fire policy for an empty-magazine trigger pull.
//
// The empty-magazine branch used to publish WeaponDryFireEvent unconditionally, so a gun with plenty
// of reserve ammo still clicked before its automatic reload started. This type is the whole decision:
// start a reload when one can start, and publish the dry-fire click only when none started.
//
// Unity-free on purpose: the offline NUnitLite suite links this file directly.
namespace Zombera.Combat
{
    public static class EmptyMagazineResponse
    {
        /// <summary>
        ///     True when the empty magazine should start a reload now. Mirrors TryReload's own guards
        ///     (no auto-reload, full magazine, already reloading, no reserve) so an attempt that is
        ///     guaranteed to fail is never made and never suppresses the click.
        /// </summary>
        public static bool ShouldAttemptReload(
            bool autoReloadOnEmpty,
            bool magazineFull,
            bool alreadyReloading,
            int reserveRounds)
        {
            if (!autoReloadOnEmpty) { return false; }
            if (magazineFull) { return false; }
            if (alreadyReloading) { return false; }
            return reserveRounds > 0;
        }

        /// <summary>
        ///     True when no reload is under way and none started on this pull, so the trigger is a
        ///     genuine dry fire. A reload that started (or that was already running) is silent about
        ///     the click: the gun is not dry.
        /// </summary>
        public static bool ShouldPublishDryFire(bool reloadStarted, bool alreadyReloading)
        {
            return !reloadStarted && !alreadyReloading;
        }
    }
}
