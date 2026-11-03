#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine.Profiling;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Shared rule for the grant sequences logged by the play-mode slot probe. A valid sequence grants the
    ///     Visual flag, loses it, and later grants it again. Light-only grants count as losing Visual.
    /// </summary>
    public static class VfxGrantSequence
    {
        public static bool IsValid(string[] sequence)
        {
            if (sequence == null) return false;

            var stage = 0;
            for (var i = 0; i < sequence.Length; i++)
            {
                if (!Enum.TryParse<VfxGrant>(sequence[i], out var grant)) return false;
                var visual = (grant & VfxGrant.Visual) != 0;

                if (stage == 0)
                {
                    if (visual) stage = 1;
                }
                else if (stage == 1)
                {
                    if (!visual) stage = 2;
                }
                else if (visual)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    ///     Allocation detection shared by the synchronous loop and its tests. Any collection, or more than 64 KiB
    ///     of total/Mono memory growth, counts as detected; the thresholds are exclusive.
    /// </summary>
    public static class VfxAllocLoopRule
    {
        public const long MemoryToleranceBytes = 65536L;

        public static bool Detected(int gcCountDelta, long totalDelta, long monoDelta)
        {
            return gcCountDelta > 0
                   || totalDelta > MemoryToleranceBytes
                   || monoDelta > MemoryToleranceBytes;
        }
    }

    /// <summary>
    ///     Allocation snapshot shared by the slot loop and its offline tests. Pass includeMono=false outside Unity:
    ///     it skips the Profiler call, so the remaining counters are pure .NET and the same rule still applies.
    /// </summary>
    public struct VfxAllocSnapshot
    {
        public int collections;
        public long totalMemory;
        public long monoUsed;

        /// <summary>Forces pending garbage out before the first snapshot so a clean run starts settled.</summary>
        public static void Settle()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        public static VfxAllocSnapshot Take(bool includeMono)
        {
            return new VfxAllocSnapshot
            {
                collections = CountCollections(),
                totalMemory = GC.GetTotalMemory(false),
                monoUsed = includeMono ? Profiler.GetMonoUsedSizeLong() : 0L
            };
        }

        public static bool Detected(VfxAllocSnapshot before, VfxAllocSnapshot after)
        {
            return VfxAllocLoopRule.Detected(
                after.collections - before.collections,
                after.totalMemory - before.totalMemory,
                after.monoUsed - before.monoUsed);
        }

        private static int CountCollections()
        {
            var total = 0;
            for (var generation = 0; generation <= GC.MaxGeneration; generation++)
                total += GC.CollectionCount(generation);
            return total;
        }
    }
}
#endif
