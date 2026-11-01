// Scope: loot cues. It subscribes three live publishers: ItemPickedUpEvent (world ItemPickup), ContainerLootedEvent
// (legacy LootContainer) and InventoryWorld.SearchCompleted (baked house containers). No per-frame work and no
// allocation per event.

#region

using UnityEngine;
using Zombera.Core;
using Zombera.Inventory;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: plays <see cref="SfxCueKind.LootPickup" /> for a world item
    ///     pickup (<see cref="ItemPickedUpEvent" />), a legacy container loot (<see cref="ContainerLootedEvent" />),
    ///     and a completed house-container search (<see cref="InventoryWorld.SearchCompleted" />). The container
    ///     routes are disjoint by construction: a <c>ContainerBehaviour</c> refuses to register when a legacy
    ///     <c>LootContainer</c> is present.
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        private const string TagLootPickup = "loot.pickup";

        private void SubscribeUiLootBuild(CoreEventBus bus)
        {
            bus.Subscribe<ItemPickedUpEvent>(OnItemPickedUp);
            bus.Subscribe<ContainerLootedEvent>(OnLootTaken);
            InventoryWorld.SearchCompleted += OnContainerSearchCompleted;
        }

        private void UnsubscribeUiLootBuild(CoreEventBus bus)
        {
            bus.Unsubscribe<ItemPickedUpEvent>(OnItemPickedUp);
            bus.Unsubscribe<ContainerLootedEvent>(OnLootTaken);
            InventoryWorld.SearchCompleted -= OnContainerSearchCompleted;
        }

        private void OnItemPickedUp(ItemPickedUpEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxCueKind.LootPickup, gameEvent.Position, TagLootPickup);
        }

        private void OnLootTaken(ContainerLootedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxCueKind.LootPickup, gameEvent.Position, TagLootPickup);
        }

        /// <summary>
        ///     The house-container route has no CoreEventBus event; the registry record holds the position the
        ///     container registered at. A completed search is the only raise, so every call is one loot.
        /// </summary>
        private void OnContainerSearchCompleted(object source, ContainerSearchOutcome outcome)
        {
            if (!GameplayActive()) return;
            if (!InventoryWorld.Registry.TryGet(outcome.ContainerId, out var record)) return;
            var point = record.Position;
            Play(SfxCueKind.LootPickup, new Vector3(point.X, point.Y, point.Z), TagLootPickup);
        }
    }
}
