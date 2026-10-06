#region

using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Read and control which squad unit is currently player-controlled.
    /// </summary>
    /// <remarks>
    ///     THE HOOKS EXIST FOR TESTS, AND THE PATTERN IS ALREADY ESTABLISHED HERE — <c>ApplyDevModeSpawnInventoryTo</c>
    ///     is documented as reaching past a field that is only constructed in <c>Awake</c> so a test scene can
    ///     drive it. This follows the same shape for the same reason: <c>ActivateControlledUnit</c> is private and
    ///     its delegate is wired internally, so without these a test cannot swap units at all, and "can you swap
    ///     players while paused" would have to be answered by hand every time.
    /// </remarks>
    public sealed partial class PlayerSpawner
    {
        /// <summary>The unit the player is currently controlling, or null before one is activated.</summary>
        public Unit ActiveControlledUnit => _activeControlledUnit;

        /// <summary>
        ///     Activates <paramref name="unit"/> as the controlled unit, exactly as clicking its portrait does.
        /// </summary>
        /// <returns>True when the unit was accepted; false when it is not a controllable squad unit.</returns>
        public bool ActivateControlledUnitForTests(Unit unit)
        {
            if (!IsControllableSquadUnit(unit)) return false;

            ActivateControlledUnit(unit);
            return _activeControlledUnit == unit;
        }
    }
}
