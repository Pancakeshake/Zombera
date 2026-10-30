using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Deterministic per-prefix numbering for the legacy <c>LootContainer</c> ids
    ///     (<c>corpse:&lt;n&gt;</c>, <c>drop:&lt;n&gt;</c>, <c>legacy:&lt;locationType&gt;:&lt;n&gt;</c>).
    /// </summary>
    /// <remarks>
    ///     The core already formats these ids through <see cref="ContainerIds" />, and
    ///     <c>DeathDropsBehaviour</c> owns the <c>corpse:&lt;n&gt;</c> counter for real corpses. This
    ///     allocator is the legacy-prop counterpart: it keeps one counter per prefix and skips any id the
    ///     live registry already holds, so a legacy corpse/drop can never shadow a real one. Counters
    ///     restart with the domain (deterministic for a deterministic enable order) — a streamed world is
    ///     not guaranteed to enable containers in the same order twice, which is why house props use the
    ///     stable <c>house:&lt;key&gt;:&lt;propIndex&gt;</c> scheme instead.
    /// </remarks>
    public static class ContainerIdAllocator
    {
        private static readonly Dictionary<string, int> _next = new();

        /// <summary>Next unused id for <paramref name="prefix" />, e.g. <c>corpse:3</c>.</summary>
        public static string Next(string prefix)
        {
            var key = string.IsNullOrEmpty(prefix) ? "legacy" : prefix;
            var registry = InventoryRuntime.Registry;
            while (true)
            {
                var number = _next.TryGetValue(key, out var current) ? current : 1;
                _next[key] = number + 1;
                var id = key + ":" + number.ToString(CultureInfo.InvariantCulture);
                if (!registry.TryGet(id, out _))
                {
                    return id;
                }
            }
        }

        /// <summary>Id for a legacy location type, e.g. <c>legacy:House</c> as the prefix.</summary>
        public static string NextForLocation(LootLocationType locationType)
        {
            return Next("legacy:" + locationType.ToString());
        }

        /// <summary>Test hook: restarts every counter and forgets all issued numbers.</summary>
        public static void ResetForTests()
        {
            _next.Clear();
        }
    }
}
