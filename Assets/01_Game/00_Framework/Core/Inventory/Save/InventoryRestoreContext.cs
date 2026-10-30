using System;

namespace Zombera.Inventory
{
    /// <summary>
    /// Everything a restore needs: the runtime catalog, the allocator to keep monotonic, the
    /// container registry, and the unit lookup by saved unit id. Unknown ids are counted, never
    /// thrown.
    /// </summary>
    public sealed class InventoryRestoreContext
    {
        public InventoryRestoreContext(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            IContainerRegistry registry)
            : this(catalog, ids, registry, null, null, null)
        {
        }

        public InventoryRestoreContext(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            IContainerRegistry registry,
            Func<string, ItemContainer> bagFor,
            Func<string, UnitEquipment> equipmentFor,
            Func<ContainerSaveData, ItemContainer> containerFactory)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Ids = ids ?? throw new ArgumentNullException(nameof(ids));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            BagFor = bagFor;
            EquipmentFor = equipmentFor;
            ContainerFactory = containerFactory;
        }

        public ItemCatalog Catalog { get; }
        public ItemInstanceIdAllocator Ids { get; }
        public IContainerRegistry Registry { get; }

        /// <summary>Unit lookup by <c>unitSaveId</c>; null means that unit is not loaded.</summary>
        public Func<string, ItemContainer> BagFor { get; }

        public Func<string, UnitEquipment> EquipmentFor { get; }

        /// <summary>Optional override used when the registry has no live container for an id.</summary>
        public Func<ContainerSaveData, ItemContainer> ContainerFactory { get; }

        /// <summary>Items skipped because their def id or slot is unknown. Reset per Apply.</summary>
        public int SkippedItems { get; private set; }

        internal void BeginApply()
        {
            SkippedItems = 0;
        }

        internal void Skip()
        {
            SkippedItems++;
        }

        internal void Skip(int count)
        {
            if (count > 0)
            {
                SkippedItems += count;
            }
        }

        internal ItemContainer ResolveContainer(ContainerSaveData data)
        {
            if (Registry.TryGet(data.containerId, out var record) &&
                record.Store is ItemContainer existing)
            {
                return existing;
            }

            var factory = ContainerFactory;
            if (factory != null)
            {
                return factory(data);
            }

            return CreateContainer(data);
        }

        private ItemContainer CreateContainer(ContainerSaveData data)
        {
            var owner = RestoreOwner(data);
            var container = new ItemContainer(
                data.containerId,
                owner,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                Ids,
                Catalog);
            var record = new ContainerRecord(
                data.containerId,
                (ContainerKind)data.kind,
                owner,
                new WorldPoint(data.x, data.y, data.z),
                data.baseId,
                container,
                string.Empty,
                string.Empty,
                string.Empty,
                0u);
            Registry.Register(record);
            return container;
        }

        internal static ItemOwner RestoreOwner(ContainerSaveData data)
        {
            switch ((OwnerKind)data.ownerKind)
            {
                case OwnerKind.Player:
                    return ItemOwner.Player;
                case OwnerKind.Household:
                    return ItemOwner.Household(data.ownerKey);
                case OwnerKind.Person:
                    return ItemOwner.Person(data.ownerPersonId);
                case OwnerKind.Faction:
                    return ItemOwner.Faction(data.ownerKey);
                default:
                    return ItemOwner.None;
            }
        }
    }
}
