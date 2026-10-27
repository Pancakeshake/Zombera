#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    // Region-population rules for the outbreak gate. Split out of the 465-line OutbreakGate.cs so the
    // ramp target stays a PURE function: no clock, no scene, no mutation. EditMode/offline tests cover it.
    public static partial class OutbreakGate
    {
        /// <summary>
        ///     A region's zombie target while the gate is open: <c>ceil(population * spawnRateMultiplier)</c>.
        /// </summary>
        /// <remarks>
        ///     The CEILING is what makes an open gate produce at least one zombie per populated region even at
        ///     the opening trickle (0.25x); without it, rounding down would let a small region stay at zero for a
        ///     whole day. A closed gate (multiplier 0, or NaN/negative from a malformed override) targets zero,
        ///     because the region path must never spawn while <see cref="AllowsSpawning" /> is false.
        ///     <para>
        ///         The target is deliberately NOT clamped to <c>population</c>: the multiplier is defined in
        ///         [0,1] by <see cref="ResolveSpawnRateMultiplier" />, so the result already cannot exceed it.
        ///         Clamping here would hide a future multiplier bug behind a second, silent rule.
        ///     </para>
        /// </remarks>
        public static int ResolveRegionZombieTarget(int population, float spawnRateMultiplier)
        {
            if (population <= 0) return 0;

            // Written as a negated comparison so NaN also takes the zero branch.
            if (!(spawnRateMultiplier > 0f)) return 0;

            return Mathf.CeilToInt(population * spawnRateMultiplier);
        }
    }
}
