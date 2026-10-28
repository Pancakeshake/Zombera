// UnitTurnedEvent.cs
// Published once a dead unit has actually become a zombie. Carries both ids so listeners can retire the
// dead unit and adopt the new one without matching by name.

using UnityEngine;
using Zombera.Core;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Raised after a death turn has spawned its zombie. <see cref="BodyId" /> is the resolved catalogue
    ///     body id, which is empty when the spawn fell back to the type's prefab chain.
    /// </summary>
    public struct UnitTurnedEvent : IGameEvent
    {
        public string DeadUnitId { get; set; }
        public string ZombieUnitId { get; set; }
        public string BodyId { get; set; }

        /// <summary>Population layer id of the dead unit, or -1 when it did not come from the population layer.</summary>
        public int PersonId { get; set; }

        public Vector3 Position { get; set; }
    }
}
