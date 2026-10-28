// PopulationPersonId.cs
// The population layer's stable person id for one unit. It travels with a death, a collapse and a turn
// so listeners can correlate the corpse with the person it was, and -1 means "not from the population".

#region

using UnityEngine;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Carries the population layer's id for the unit it sits on. <see cref="Of" /> is the single read
    ///     publishers need; it returns -1 when the unit has no id.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PopulationPersonId : MonoBehaviour
    {
        /// <summary>The population person id, or -1 when this unit is not part of the population layer.</summary>
        public int Value = -1;

        /// <summary>Returns the unit's person id, or -1 when the unit is null or carries no component.</summary>
        public static int Of(Component unitOrNull)
        {
            if (unitOrNull == null) return -1;

            return unitOrNull.TryGetComponent(out PopulationPersonId identity) ? identity.Value : -1;
        }
    }
}
