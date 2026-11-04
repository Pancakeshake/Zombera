// Scope: tie/free notifications. A tie never reuses KnockoutEnded: that event means "conscious again"
// and drives PerceptionService's wake reaction, while a tie is a separate restraint with no timer.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>Raised once when a living unit becomes tied.</summary>
    public struct UnitTied : IGameEvent
    {
        public Unit Target { get; set; }
        public Vector3 Position { get; set; }
    }

    /// <summary>Raised once when a tie ends for any reason other than death or pooling.</summary>
    public struct UnitFreed : IGameEvent
    {
        public Unit Target { get; set; }
        public Unit Freer { get; set; }
        public Vector3 Position { get; set; }
    }
}
