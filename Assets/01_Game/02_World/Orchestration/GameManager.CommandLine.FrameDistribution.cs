#region

using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Per-second frame distribution for the built-player measurement window.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. <c>meanFrameMs</c> and <c>worstFrameMs</c> are the only two numbers the window used to
    ///     report, and a mean cannot describe a frame distribution: measured runs report a 12-14 ms mean against a
    ///     323-337 ms worst frame, which is either one hitch at join or a hitch every few seconds - and those need
    ///     opposite fixes. This is the same reasoning that put per-second buckets into the editor's frames.txt.
    ///     <para>
    ///         The window runs uncapped, so a frame sitting exactly on a multiple of the refresh interval is a
    ///         FLOOR rather than a cost; the stall counts use absolute thresholds for that reason.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        /// <summary>Frames landing inside one wall-clock second of the measurement window.</summary>
        private sealed class FrameBucket
        {
            public int Second;
            public int Frames;
            public float TotalMs;
            public float MaxMs;
            public int Over50Ms;
            public int Over100Ms;
        }

        /// <summary>Frames above these are what a player perceives as a hitch, not as frame pacing.</summary>
        private const float StallThresholdMs = 50f;

        private const float SevereStallThresholdMs = 100f;

        /// <summary>Seconds whose stats are printed. A 15-20 s window fits well inside this.</summary>
        private const int MaxBucketsPrinted = 40;

        private static void AccumulateBucket(List<FrameBucket> buckets, float elapsedSeconds, float deltaSeconds)
        {
            var second = Mathf.FloorToInt(elapsedSeconds);
            var ms = deltaSeconds * 1000f;

            // The list is only ever appended to in time order, so the tail is the current second.
            if (buckets.Count == 0 || buckets[buckets.Count - 1].Second != second)
                buckets.Add(new FrameBucket { Second = second });

            var bucket = buckets[buckets.Count - 1];
            bucket.Frames++;
            bucket.TotalMs += ms;
            if (ms > bucket.MaxMs) bucket.MaxMs = ms;
            if (ms > StallThresholdMs) bucket.Over50Ms++;
            if (ms > SevereStallThresholdMs) bucket.Over100Ms++;
        }

        /// <summary>
        ///     Prints where the stalls are, and whether any of them repeat.
        /// </summary>
        private static void LogFrameDistribution(List<FrameBucket> buckets)
        {
            if (buckets == null || buckets.Count == 0) return;

            var printed = Mathf.Min(buckets.Count, MaxBucketsPrinted);
            for (var i = 0; i < printed; i++)
            {
                var bucket = buckets[i];
                var meanMs = bucket.Frames > 0 ? bucket.TotalMs / bucket.Frames : 0f;

                Debug.Log("[BuildReport]   t=" + bucket.Second + "-" + (bucket.Second + 1) + "s frames=" +
                          bucket.Frames +
                          " meanMs=" + meanMs.ToString("F1", CultureInfo.InvariantCulture) +
                          " maxMs=" + bucket.MaxMs.ToString("F1", CultureInfo.InvariantCulture) +
                          " stalls50=" + bucket.Over50Ms +
                          " stalls100=" + bucket.Over100Ms);
            }

            if (buckets.Count > printed)
                Debug.Log("[BuildReport]   (" + (buckets.Count - printed) + " more seconds not shown)");

            // The summary that decides which problem this is: a stall in most seconds is a recurring cost, a stall
            // in one second is a transition. Reporting both keeps a single join hitch from reading as a stutter.
            var secondsWithStall = 0;
            var worstSecond = 0;
            var worstSecondMax = 0f;

            for (var i = 0; i < buckets.Count; i++)
            {
                var bucket = buckets[i];
                if (bucket.Over50Ms > 0) secondsWithStall++;
                if (bucket.MaxMs <= worstSecondMax) continue;

                worstSecondMax = bucket.MaxMs;
                worstSecond = bucket.Second;
            }

            Debug.Log("[BuildReport] stallSummary seconds=" + buckets.Count +
                      " secondsWithAStall=" + secondsWithStall +
                      " worstSecond=t=" + worstSecond + "s maxMs=" +
                      worstSecondMax.ToString("F1", CultureInfo.InvariantCulture) +
                      (secondsWithStall <= 1
                          ? " - a stall in ONE second is a transition (join, a big spawn), not a recurring cost"
                          : " - stalls recur across seconds, so this is steady-state work rather than a one-off"));
        }
    }
}
