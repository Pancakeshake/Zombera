// Scope: event payloads for direct-control dodge and blocked-hit presentation listeners (SFX chat contract).

#region

using UnityEngine;
using Zombera.Core;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>Raised when a direct-control dodge actually starts.</summary>
    public struct UnitDodgedEvent : IGameEvent
    {
        public Unit Unit { get; set; }
        public Vector3 Position { get; set; }
        public Vector3 Direction { get; set; }
    }

    /// <summary>
    ///     Raised when a landed melee hit is applied to a defender that is blocking.
    ///     <see cref="DamageAfterBlock" /> is what the block left of the rolled damage.
    /// </summary>
    public struct UnitBlockedHitEvent : IGameEvent
    {
        public Unit Defender { get; set; }
        public Unit Attacker { get; set; }
        public Vector3 Position { get; set; }
        public float DamageAfterBlock { get; set; }

        /// <summary>True when the block was a parry: DamageAfterBlock is 0.</summary>
        public bool Parried { get; set; }
    }

    /// <summary>Raised when a live block breaks, by a hit or by running out of hold stamina.</summary>
    public struct UnitBlockBrokenEvent : IGameEvent
    {
        public Unit Unit { get; set; }
        public Vector3 Position { get; set; }

        /// <summary>True when the hold drained to 0 stamina, false when a hit broke the block.</summary>
        public bool OutOfStamina { get; set; }
    }
}
