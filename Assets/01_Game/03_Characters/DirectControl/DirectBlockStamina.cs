// Scope: pure hold-block stamina math shared by the runtime and the offline tests.

#region

using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Hold-block stamina drain and regen-pause arithmetic. Pure functions over floats so the
    ///     runtime and the offline simulation use exactly the same rules.
    /// </summary>
    public static class DirectBlockStamina
    {
        /// <summary>Stamina spent holding a block for one frame; negative inputs clamp to 0.</summary>
        public static float HoldDrain(float holdPerSecond, float deltaTime)
        {
            return Mathf.Max(0f, holdPerSecond) * Mathf.Max(0f, deltaTime);
        }

        /// <summary>True when the post-drain stamina leaves nothing to hold the block with.</summary>
        public static bool Breaks(float staminaAfterDrain)
        {
            return staminaAfterDrain <= 0f;
        }

        /// <summary>
        ///     Gates the rising edge of a block: stamina must reach the (non-negative) minimum. A block
        ///     that is already up is not re-checked, so it may keep draining all the way to 0.
        /// </summary>
        public static bool CanRaise(float stamina, float minRaiseStamina)
        {
            return stamina >= Mathf.Max(0f, minRaiseStamina);
        }

        /// <summary>
        ///     Extends the regen pause to <c>now + regenDelaySeconds</c>, never moving it backwards.
        /// </summary>
        public static float HoldRegenCooldown(float currentCooldownAt, float now, float regenDelaySeconds)
        {
            return Mathf.Max(currentCooldownAt, now + Mathf.Max(0f, regenDelaySeconds));
        }
    }
}
