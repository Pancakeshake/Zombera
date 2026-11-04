// Pure regeneration policy shared by the editor tool and the offline house tests: a stable per-prefab seed and
// the roof-presence rule. No UnityEngine dependency, so the tests can link this file without a Unity host.

using System;

namespace Zombera.Interiors
{
    /// <summary>Deterministic inputs for regenerate-in-place, independent of runtime hash codes.</summary>
    public static class HouseRegenerationPolicy
    {
        /// <summary>FNV-1a offset basis, named so the seed recipe has one documented starting point.</summary>
        public const int RegenerationSeedBase = unchecked((int)2166136261u);

        /// <summary>
        ///     A stable 31-bit seed for <paramref name="assetPath" />. The path is normalised to forward slashes
        ///     and hashed with FNV-1a, never <see cref="string.GetHashCode" />: that value is process-randomised
        ///     and would make the same house regenerate differently between editor sessions.
        /// </summary>
        public static int SeedFor(string assetPath)
        {
            var path = (assetPath ?? string.Empty).Replace('\\', '/').Trim();
            var hash = unchecked((uint)RegenerationSeedBase);
            for (var i = 0; i < path.Length; i++)
            {
                hash ^= path[i];
                hash *= 16777619u;
            }

            var seed = (int)(hash & 0x7FFFFFFFu);
            return seed == 0 ? 1 : seed;
        }

        /// <summary>
        ///     The C1 guard: a house with rooms must have at least one Roof child. A roofed shell is the default;
        ///     an empty Roof is only legitimate for a house that genuinely has no room content.
        /// </summary>
        public static bool IsRoofMissingForRooms(bool hasRooms, int roofChildCount) =>
            hasRooms && roofChildCount <= 0;

        /// <summary>
        ///     R1 batch rule: a real run stops at the first house that is not ok, so a failure cannot leave
        ///     later houses regenerated beside it. A dry run never generates, so it keeps visiting every
        ///     house and reports all resolutions. Pure so the offline tests can prove both paths.
        /// </summary>
        public static bool ShouldStopBatch(bool dryRun, bool houseOk) => !dryRun && !houseOk;

        /// <summary>
        ///     Plan-baker write rule: a source prefab is saved only when binding actually changed it — a
        ///     HouseIdentity was just added, or the serialized <c>_plan</c> reference differed. An untouched
        ///     prefab must stay byte-identical, so its default HouseIdentity fields are never appended.
        /// </summary>
        public static bool NeedsSourceWrite(bool identityAdded, bool propertiesChanged) =>
            identityAdded || propertiesChanged;
    }
}
