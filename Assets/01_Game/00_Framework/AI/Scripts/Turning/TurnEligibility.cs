// TurnEligibility.cs
// Per-unit opt-out for the death-to-turn flow. The future head-damage system sets HeadDestroyed;
// AlreadyTurned keeps this unit from producing a second zombie even if another system schedules it.

#region

using UnityEngine;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Optional component on a unit that can turn on death. A unit without this component is
    ///     eligible, so nothing has to be authored just to opt in.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TurnEligibility : MonoBehaviour
    {
        /// <summary>Set by the head-damage system. A corpse without a head cannot turn.</summary>
        public bool HeadDestroyed { get; set; }

        /// <summary>True once this unit has produced its zombie.</summary>
        public bool AlreadyTurned { get; private set; }

        /// <summary>Called by the service after a successful spawn. Internal to the AI assembly.</summary>
        internal void MarkTurned()
        {
            AlreadyTurned = true;
        }
    }
}
