// Scope: synthetic device-free input used by the editor direct-control probe during play tests.

#region

using UnityEngine;

#endregion

namespace Zombera.World.Input
{
    /// <summary>
    ///     When <see cref="Enabled" />, <see cref="PlayerInputController" /> ORs these values with the real
    ///     devices so an editor probe can drive select / move / attack / block / dodge without a keyboard.
    ///     The two request flags are consumed once, by the frame that acts on them.
    /// </summary>
    public static class DirectControlSyntheticInput
    {
        public static bool Enabled;
        public static Vector2 Move;
        public static bool BlockHeld;
        public static bool FireHeld;
        public static bool DodgeRequested;
        public static bool AttackRequested;

        /// <summary>When set (and <see cref="Enabled" />), the mouse ground point is replaced by <see cref="AimPoint" />.</summary>
        public static bool AimOverride;

        public static Vector3 AimPoint;

        public static bool ConsumeDodgeRequested()
        {
            if (!DodgeRequested) return false;

            DodgeRequested = false;
            return true;
        }

        public static bool ConsumeAttackRequested()
        {
            if (!AttackRequested) return false;

            AttackRequested = false;
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Enabled = false;
            Move = Vector2.zero;
            BlockHeld = false;
            FireHeld = false;
            DodgeRequested = false;
            AttackRequested = false;
            AimOverride = false;
            AimPoint = Vector3.zero;
        }
    }
}
