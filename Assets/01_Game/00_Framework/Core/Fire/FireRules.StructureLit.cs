// Scope: F1b1 fire core - the structure-lit push policy shared with the world adapter.
using System;

namespace Zombera.Fire
{
    public static partial class FireRules
    {
        /// <summary>Smallest intensity move that is worth re-pushing to a structure light.</summary>
        public const float StructureLitPushStep = 0.05f;

        /// <summary>
        ///     Decides whether a structure light needs a new intensity push. Unlit fires never push.
        ///     The first positive intensity after zero always pushes, so the ignition edge's zero push
        ///     cannot leave the light unregistered; afterwards only a full step pushes.
        /// </summary>
        public static bool ShouldPushStructureLit(bool isLit, float current01, float lastPushed01)
        {
            if (!isLit) return false;
            if (lastPushed01 <= 0f && current01 > 0f) return true;

            return Math.Abs(current01 - lastPushed01) >= StructureLitPushStep;
        }
    }
}
