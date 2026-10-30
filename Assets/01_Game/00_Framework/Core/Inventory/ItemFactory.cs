using System;

namespace Zombera.Inventory
{
    public sealed class ItemFactory
    {
        private readonly ItemCatalog _catalog;
        private readonly ItemInstanceIdAllocator _ids;

        public ItemFactory(ItemCatalog catalog, ItemInstanceIdAllocator ids)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        }

        public ItemCatalog Catalog { get { return _catalog; } }
        public ItemInstanceIdAllocator Ids { get { return _ids; } }

        public ItemInstance Create(
            string defId,
            int quantity = 1,
            ItemQuality quality = ItemQuality.Common)
        {
            return CreateCore(defId, quantity, quality, 0L);
        }

        public ItemInstance CreateStack(
            string defId,
            int quantity,
            ItemQuality quality,
            long stolenFromOwnerKey)
        {
            return CreateCore(defId, quantity, quality, stolenFromOwnerKey);
        }

        private ItemInstance CreateCore(
            string defId,
            int quantity,
            ItemQuality quality,
            long stolenFromOwnerKey)
        {
            var def = _catalog.Get(defId);
            if (quantity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(quantity));
            }

            var stackQuantity = def.Stackable ? Math.Min(quantity, def.MaxStack) : 1;
            var stolen = def.Category == ItemCategory.Currency ? 0L : stolenFromOwnerKey;
            return new ItemInstance(_ids.Allocate(), def.Id, stackQuantity, quality, 1f, 1f)
            {
                StolenFromOwnerKey = stolen
            };
        }
    }
}
