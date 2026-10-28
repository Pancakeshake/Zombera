// Scope: serialized tunables for direct-control block and dodge.

#region

using System;

#endregion

namespace Zombera.Characters.DirectControl
{
    [Serializable]
    public struct DirectDefenseTuning
    {
        public float blockDamageReduction;
        public float blockMoveSpeedMultiplier;
        public float dodgeDistance;
        public float dodgeDurationSeconds;
        public float dodgeCooldownSeconds;
        public float dodgeIFrameSeconds;

        public static DirectDefenseTuning Default => new()
        {
            blockDamageReduction = 0.6f,
            blockMoveSpeedMultiplier = 0.5f,
            dodgeDistance = 3.0f,
            dodgeDurationSeconds = 0.35f,
            dodgeCooldownSeconds = 0.9f,
            dodgeIFrameSeconds = 0.30f
        };
    }
}
