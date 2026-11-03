// StructureLitLightRules.cs
// Scope: the Unity-free lit-only rules for StructurePointLight. A lit-only light (campfire,
// fireplace) must not register with Stealth's LightModel while its fire is out, and the intensity it
// registers is the rule intensity scaled by the source's 0..1 burn amount.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Pure rules deciding when a structure light registers and at what effective intensity.
    /// No UnityEngine types, so the unlit case is testable without a scene.
    /// </summary>
    public static class StructureLitLightRules
    {
        /// <summary>True only for piece ids whose light must follow a lit source (campfire, fireplace).</summary>
        public static bool NeedsLit(string pieceId)
        {
            return string.Equals(pieceId, "campfire", StringComparison.Ordinal) ||
                   string.Equals(pieceId, "fireplace", StringComparison.Ordinal);
        }

        /// <summary>
        /// Non-lit lights always register; a lit-only light registers only while its source is lit and
        /// still producing light. This is the unlit-never-registers guard the slot probe relies on.
        /// </summary>
        public static bool ShouldRegister(bool needsLit, bool isLit, float sourceIntensity01)
        {
            if (!needsLit)
            {
                return true;
            }

            return isLit && sourceIntensity01 > 0f;
        }

        /// <summary>
        /// Rule intensity for a non-lit light (clamped); a lit-only light multiplies it by the clamped
        /// source strength, so a dying fire fades instead of switching abruptly.
        /// </summary>
        public static float EffectiveIntensity(float ruleIntensity01, bool needsLit, float sourceIntensity01)
        {
            var rule = Clamp01(ruleIntensity01);
            if (!needsLit)
            {
                return rule;
            }

            return rule * Clamp01(sourceIntensity01);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            if (value > 1f)
            {
                return 1f;
            }

            return value;
        }
    }
}
