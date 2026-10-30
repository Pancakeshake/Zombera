using System;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Editor-installed hook for house-plan + chunk freshness. Runtime code only reads it, so a player build
    ///     (or a test) simply sees <see cref="Ensure"/> as null. Never reset at runtime.
    /// </summary>
    public static class HouseChunkPipelineHook
    {
        /// <summary>Editor binder sets this to <c>HousePlanBaker.EnsureFresh</c>; null outside the editor.</summary>
        public static Func<string> Ensure;

        /// <summary>Editor binder sets this to <c>BuildingProxyBaker.EnsureProxiesFresh</c>; null outside the editor.</summary>
        public static Func<string> EnsureProxies;

        /// <summary>Null/empty or a summary reporting <c>failed=N</c> with N &gt; 0 is a failed ensure.</summary>
        public static bool IsFailure(string summary)
        {
            if (string.IsNullOrEmpty(summary)) return true;

            const string marker = "failed=";
            var index = summary.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0) return false;

            index += marker.Length;
            var start = index;
            while (index < summary.Length && char.IsDigit(summary[index])) index++;
            if (index == start) return false;

            return int.TryParse(summary.Substring(start, index - start), out var failed) && failed > 0;
        }
    }
}
