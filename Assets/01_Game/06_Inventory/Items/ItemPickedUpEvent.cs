using UnityEngine;
using Zombera.Core;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Raised once when a world <see cref="ItemPickup" /> transfers its stack into an inventory. It lives beside
    ///     <see cref="ItemPickup" /> in Zombera.Gameplay so a pickup is not reported as a looted container.
    /// </summary>
    public struct ItemPickedUpEvent : IGameEvent
    {
        public string ItemId { get; set; }
        public int Quantity { get; set; }
        public Vector3 Position { get; set; }
        public GameObject LooterObject { get; set; }
    }
}
