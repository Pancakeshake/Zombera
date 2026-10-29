// Scope: serialized tunables for direct-control block and dodge.

#region

using System;

#endregion

namespace Zombera.Characters.DirectControl
{
    [Serializable]
    public struct DirectDefenseTuning
    {
        public float blockMoveSpeedMultiplier;

        /// <summary>Stamina needed to raise a block; an already-raised block may still drain to 0.</summary>
        public float blockMinRaiseStamina;

        public float dodgeDistance;
        public float dodgeDurationSeconds;
        public float dodgeCooldownSeconds;
        public float dodgeIFrameSeconds;

        public static DirectDefenseTuning Default => new()
        {
            blockMoveSpeedMultiplier = 0.5f,
            blockMinRaiseStamina = 8f, // MeleeDefenseRules.LightBlockStaminaCost: one light blocked hit
            dodgeDistance = 3.0f,
            dodgeDurationSeconds = 0.35f,
            dodgeCooldownSeconds = 0.9f,
            dodgeIFrameSeconds = 0.30f
        };
    }
}
