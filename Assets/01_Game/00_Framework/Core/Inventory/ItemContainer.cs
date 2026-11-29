using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class ItemContainer : IItemStore
    {
        private readonly string _storeId;
        private readonly ItemOwner _owner;
        private readonly IStoreCapacity _capacity;
        private readonly ItemInstanceIdAllocator _ids;
        private readonly ItemCatalog _catalog;
        private readonly List<ItemInstance> _items = new List<ItemInstance>();
        private readonly List<Reservation> _reservations = new List<Reservation>();
        private readonly IReadOnlyList<ItemInstance> _readOnlyItems;
        private int _version;
        private long _reservationViewOwnerKey;
        private long _nextReservationId = 1L;
        private float _usedWeightKg;
        private float _usedVolumeL;
        private ContainerGenerationRecord _generation;

        public ItemContainer(
            string storeId,
            ItemOwner owner,
            IStoreCapacity capacity,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            _storeId = storeId ?? string.Empty;
            _owner = owner;
            _capacity = capacity ?? throw new ArgumentNullException(nameof(capacity));
            _ids = ids ?? throw new ArgumentNullException(nameof(ids));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _readOnlyItems = _items.AsReadOnly();
        }

        public string StoreId { get { return _storeId; } }
        public ItemOwner Owner { get { return _owner; } }
        public int Version { get { return _version; } }

        public long ReservationViewOwnerKey
        {
            get { return _reservationViewOwnerKey; }
            set { _reservationViewOwnerKey = value; }
        }

        public IStoreCapacity Capacity { get { return _capacity; } }
        internal ItemCatalog Catalog { get { return _catalog; } }
        public float UsedWeightKg { get { return _usedWeightKg; } }
        public float UsedVolumeL { get { return _usedVolumeL; } }

        public float CapacityRatio
        {
            get
            {
                var ratio = 0f;
                var maxWeight = CapacityUsage.MaxWeightKg(_capacity);
                if (!float.IsInfinity(maxWeight))
                {
                    ratio = Math.Max(ratio, Ratio(_usedWeightKg, maxWeight));
                }

                var maxVolume = CapacityUsage.MaxVolumeL(_capacity);
                if (!float.IsInfinity(maxVolume))
                {
                    ratio = Math.Max(ratio, Ratio(_usedVolumeL, maxVolume));
                }

                return ratio;
            }
        }

        public IReadOnlyList<ItemInstance> Contents { get { return _readOnlyItems; } }

        /// <summary>Null until the first lazy loot roll; once set it is frozen for the container's life.</summary>
        public ContainerGenerationRecord Generation { get { return _generation; } }

        /// <summary>True after generation or any content mutation, so saves keep the record/contents.</summary>
        public bool Touched { get { return _generation != null || _version != 0; } }

        internal void SetGeneration(ContainerGenerationRecord generation)
        {
            _generation = generation;
        }

        public int Count(string defId)
        {
            if (string.IsNullOrEmpty(defId))
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (string.Equals(item.DefId, defId, StringComparison.Ordinal))
                {
                    total += VisibleQuantity(item);
                }
            }

            return total;
        }

        public int Count(in ItemStackKey key)
        {
            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                if (Matches(_items[i], key))
                {
                    total += VisibleQuantity(_items[i]);
                }
            }

            return total;
        }

        public int CountTag(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!_catalog.TryGet(item.DefId, out var def) || !def.HasTag(tag))
                {
                    continue;
                }

                total += VisibleQuantity(item);
            }

            return total;
        }

        public int CountStolen(string defId)
        {
            if (string.IsNullOrEmpty(defId))
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.StolenFromOwnerKey == 0L ||
                    !string.Equals(item.DefId, defId, StringComparison.Ordinal))
                {
                    continue;
                }

                total += VisibleQuantity(item);
            }

            return total;
        }

        public bool CanAdd(in ItemStackKey key, int qty)
        {
            return CanAddCore(key, qty, out _);
        }

        public bool CanAdd(string defId, int quantity)
        {
            return CanAdd(new ItemStackKey(defId, (byte)ItemQuality.Common, 0L), quantity);
        }

        public bool CanAdd(ItemInstance instance, int quantity)
        {
            if (instance == null)
            {
                return false;
            }

            return CanAdd(
                new ItemStackKey(instance.DefId, (byte)instance.Quality, instance.StolenFromOwnerKey),
                quantity);
        }

        internal bool TryGetItem(long instanceId, out ItemInstance item)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].InstanceId == instanceId)
                {
                    item = _items[i];
                    return true;
                }
            }

            item = null;
            return false;
        }

        public void CopyInstances(List<ItemInstance> buffer)
        {
            if (buffer == null)
            {
                return;
            }

            for (var i = 0; i < _items.Count; i++)
            {
                buffer.Add(_items[i]);
            }
        }

        public int CopyInstances(ItemInstance[] buffer, int offset)
        {
            if (buffer == null || offset < 0 || offset >= buffer.Length)
            {
                return 0;
            }

            var count = Math.Min(_items.Count, buffer.Length - offset);
            for (var i = 0; i < count; i++)
            {
                buffer[offset + i] = _items[i];
            }

            return count;
        }

        internal bool CanAddCore(in ItemStackKey key, int qty, out string reason, int stackCount = 1)
        {
            reason = null;
            if (qty <= 0)
            {
                reason = "quantity";
                return false;
            }

            if (!_catalog.TryGet(key.DefId, out var def))
            {
                reason = "unknown def";
                return false;
            }

            if (def.MaxStack < 1)
            {
                reason = "max stack";
                return false;
            }

            if (!def.Stackable && qty != stackCount)
            {
                reason = "non-stackable quantity";
                return false;
            }

            return CapacityUsage.Accepts(_capacity, def, qty, out reason);
        }

        private static bool Matches(ItemInstance item, in ItemStackKey key)
        {
            return (byte)item.Quality == key.Quality &&
                   item.StolenFromOwnerKey == key.StolenFromOwnerKey &&
                   string.Equals(item.DefId, key.DefId, StringComparison.Ordinal);
        }

        private static float Ratio(float used, float maximum)
        {
            if (maximum > 0f)
            {
                return used / maximum;
            }

            return used > 0f ? float.PositiveInfinity : 0f;
        }

        private void RecalculateUsage()
        {
            var weight = 0f;
            var volume = 0f;
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!_catalog.TryGet(item.DefId, out var def))
                {
                    continue;
                }

                weight += def.WeightKg * item.Quantity;
                volume += def.VolumeL * item.Quantity;
            }

            _usedWeightKg = weight;
            _usedVolumeL = volume;
            CapacityUsage.SetUsed(_capacity, weight, volume);
        }

        private void BumpVersion()
        {
            unchecked
            {
                _version++;
            }
        }

        private void AfterMutation()
        {
            BumpVersion();
            RecalculateUsage();
        }
    }
}

