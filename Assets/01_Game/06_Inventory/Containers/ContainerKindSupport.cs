using System;
using Zombera.Interiors;
using Zombera.Props;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Bridges the baked prop metadata to the core container model: container-kind parsing, the
    ///     kind's default volume, house-owner mapping and the legacy location-to-kind fallback.
    /// </summary>
    /// <remarks>
    ///     Pure and allocation-free per call. The default kind catalog is created once because a
    ///     <c>ContainerBehaviour</c> only needs its volume; authored loot tables are installed into
    ///     <see cref="InventoryWorld" /> separately and do not change the kind's capacity.
    /// </remarks>
    public static class ContainerKindSupport
    {
        private static readonly ContainerKindCatalog _kinds = ContainerKindCatalog.CreateDefault();

        /// <summary>Parses a serialised kind name, case-insensitively, into the core enum.</summary>
        public static bool TryParse(string kindName, out ContainerKind kind)
        {
            kind = ContainerKind.None;
            if (string.IsNullOrWhiteSpace(kindName))
            {
                return false;
            }

            return Enum.TryParse(kindName, true, out kind) && kind != ContainerKind.None;
        }

        /// <summary>Kind's authored volume, or the prop's override when it is positive.</summary>
        public static float VolumeFor(ContainerKind kind, float volumeOverrideL)
        {
            if (volumeOverrideL > 0f)
            {
                return volumeOverrideL;
            }

            return _kinds.TryGet(kind, out var def) ? def.VolumeL : 0f;
        }

        /// <summary>
        ///     House ownership as the core owner type: a player home is <see cref="ItemOwner.Player" />,
        ///     any other owned house becomes a household keyed by its stable key so taking from it is
        ///     theft, and an unowned house is <see cref="ItemOwner.None" />.
        /// </summary>
        public static ItemOwner OwnerFor(HouseOwner owner, string houseStableKey)
        {
            switch (owner)
            {
                case HouseOwner.Player:
                    return ItemOwner.Player;
                case HouseOwner.Faction:
                    return ItemOwner.Household(houseStableKey);
                default:
                    return ItemOwner.None;
            }
        }

        /// <summary>
        ///     Legacy <see cref="LootContainer" /> kind: the prefab-name table wins, then the location
        ///     type supplies a sensible fallback so every legacy container has a searchable kind.
        /// </summary>
        public static ContainerKind LegacyKind(LootLocationType locationType, string prefabName)
        {
            if (ContainerKindTable.TryMatch(prefabName, out var matched) && matched != ContainerKind.None)
            {
                return matched;
            }

            switch (locationType)
            {
                case LootLocationType.Hospital:
                    return ContainerKind.MedicineCabinet;
                case LootLocationType.PoliceStation:
                    return ContainerKind.Evidence;
                case LootLocationType.MilitaryBase:
                    return ContainerKind.Crate;
                default:
                    return ContainerKind.Stash;
            }
        }
    }
}
