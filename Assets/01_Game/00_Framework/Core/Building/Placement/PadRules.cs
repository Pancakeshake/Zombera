// Terrain pad decisions for the footprint height error (PLAN §5.6 / R2).
using System;

namespace Zombera.Building
{
    public enum PadDecision
    {
        /// <summary>≤ 0.3 m: place immediately and issue a small FlattenImmediate terrain edit.</summary>
        FlattenImmediate = 0,

        /// <summary>0.3–1.0 m: the foundation/stilt absorbs it; no terrain edit.</summary>
        Absorbed = 1,

        /// <summary>&gt; 1.0 m: placement fails NeedsPad; RequestFlattenPad is a job offered first.</summary>
        NeedsPad = 2
    }

    /// <summary>
    /// Banded pad rule. The error is the largest height deviation under the footprint, in metres, and is
    /// compared on its magnitude. Boundaries belong to the lower band: exactly 0.3 m flattens immediately
    /// and exactly 1.0 m is still absorbed.
    /// </summary>
    public static class PadRules
    {
        public const float FlattenImmediateMaxMeters = 0.3f;
        public const float AbsorbedMaxMeters = 1.0f;

        public static PadDecision Decide(float heightError)
        {
            var error = MathF.Abs(heightError);
            if (error <= FlattenImmediateMaxMeters)
            {
                return PadDecision.FlattenImmediate;
            }

            return error <= AbsorbedMaxMeters ? PadDecision.Absorbed : PadDecision.NeedsPad;
        }
    }
}
