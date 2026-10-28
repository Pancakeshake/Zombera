// UnitCollapsedEvent.cs
// Published when an outbreak director has made a living NPC fall. The death itself travels on
// UnitDeathEvent; this event exists so audio/UI barks can react to the collapse specifically.

#region

using UnityEngine;
using Zombera.Core;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Raised after a collapse killed its unit, carrying the id and world position the unit fell at.
    /// </summary>
    public struct UnitCollapsedEvent : IGameEvent
    {
        public string UnitId { get; set; }

        /// <summary>Population layer id, or -1 when the unit did not come from the population layer.</summary>
        public int PersonId { get; set; }

        public Vector3 Position { get; set; }
    }
}
