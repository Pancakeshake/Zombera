// C2a: Crafting consumes Inventory's ItemStoreSet through the ICraftStores seam (PLAN.md §3/§13).
// Inventory owns item state; this adapter only maps requests/tiers and keeps reusable buffers.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Crafting
{
    /// <summary>
    /// Bag-first adapter over a real <see cref="ItemStoreSet"/>. <see cref="TryTakeAll"/> is the set's
    /// atomic take (journal rollback on failure); <see cref="TryAdd"/> lands in the first store that
    /// accepts the whole quantity, so a failed call leaves every store unchanged.
    /// </summary>
    public sealed class InventoryCraftStores : ICraftStores
    {
        private readonly List<ItemRequest> _requests = new List<ItemRequest>(8);
        private readonly List<ItemInstance> _taken = new List<ItemInstance>(8);
        private readonly IReadOnlyList<ItemInstance> _lastTaken;
        private ItemStoreSet _stores;

        public InventoryCraftStores(ItemStoreSet stores)
        {
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _lastTaken = _taken.AsReadOnly();
        }

        /// <summary>
        /// The actual instances removed by the most recent successful <see cref="TryTakeAll"/> (real
        /// references, so Condition/MaxCondition are readable). The core still only sees
        /// <see cref="TakenItem"/>; this exists for a later salvage/repair adapter.
        /// </summary>
        public IReadOnlyList<ItemInstance> LastTaken
        {
            get { return _lastTaken; }
        }

        /// <summary>Reuses this adapter against another set without allocating a new instance.</summary>
        public void Rebind(ItemStoreSet stores)
        {
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _requests.Clear();
            _taken.Clear();
        }

        /// <summary>
        /// Overlap-aware dry run through the set's own journaled planner, so it makes exactly the
        /// decisions the atomic <see cref="TryTakeAll"/> will make (overlapping tag+defId lines
        /// included). This reuses the same request buffer as TryTakeAll; the set rewinds its journal
        /// before returning, leaving counters, versions and reservations unchanged.
        /// </summary>
        public bool CanTakeAll(IReadOnlyList<IngredientLine> lines)
        {
            BuildRequests(lines);
            return _stores.CanTakeAll(_requests);
        }

        public bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
        {
            _taken.Clear();
            BuildRequests(lines);
            if (!_stores.TryTakeAll(_requests, _taken))
            {
                return false;
            }

            if (taken != null)
            {
                for (var i = 0; i < _taken.Count; i++)
                {
                    var instance = _taken[i];
                    taken.Add(TakenItem.Create(
                        instance.DefId,
                        instance.Quantity,
                        QualityTier(instance.Quality)));
                }
            }

            return true;
        }

        public bool TryAdd(string defId, int qty, int qualityTier)
        {
            if (qty <= 0 || string.IsNullOrEmpty(defId))
            {
                return false;
            }

            ItemQuality quality;
            if (!TryMapTier(qualityTier, out quality))
            {
                return false;
            }

            return _stores.TryAdd(defId, qty, quality);
        }

        public int Count(string defId)
        {
            return _stores.Count(defId);
        }

        public int CountTag(string tag)
        {
            return _stores.CountTag(tag);
        }

        private void BuildRequests(IReadOnlyList<IngredientLine> lines)
        {
            _requests.Clear();
            if (lines == null)
            {
                return;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                _requests.Add(line.UsesTag
                    ? ItemRequest.ByTag(line.Tag, line.Qty)
                    : new ItemRequest(line.DefId, line.Qty));
            }
        }

        // ItemQuality is Poor=0, Common=1, Good=2, Excellent=3, Masterwork=4 — mapped explicitly
        // rather than cast, so a reordered or extended enum fails visibly here.
        private static int QualityTier(ItemQuality quality)
        {
            switch (quality)
            {
                case ItemQuality.Poor:
                    return 0;
                case ItemQuality.Common:
                    return 1;
                case ItemQuality.Good:
                    return 2;
                case ItemQuality.Excellent:
                    return 3;
                case ItemQuality.Masterwork:
                    return 4;
                default:
                    return 0;
            }
        }

        private static bool TryMapTier(int tier, out ItemQuality quality)
        {
            switch (tier)
            {
                case 0:
                    quality = ItemQuality.Poor;
                    return true;
                case 1:
                    quality = ItemQuality.Common;
                    return true;
                case 2:
                    quality = ItemQuality.Good;
                    return true;
                case 3:
                    quality = ItemQuality.Excellent;
                    return true;
                case 4:
                    quality = ItemQuality.Masterwork;
                    return true;
                default:
                    quality = ItemQuality.Common;
                    return false;
            }
        }
    }
}
