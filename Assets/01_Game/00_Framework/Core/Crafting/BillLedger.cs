// Per-bill held inputs and refund accounting (PLAN.md §13). Held sets survive interrupts and save/load.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>Serializable held-input block: plain fields only.</summary>
    [Serializable]
    public sealed class HeldBillState
    {
        public string BillId = "";
        public List<TakenItem> Items = new List<TakenItem>();
    }

    public sealed class BillLedger
    {
        private sealed class Entry
        {
            public readonly List<TakenItem> Items = new List<TakenItem>();
            public bool Active;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public bool HasHeld(string billId)
        {
            Entry entry;
            return !string.IsNullOrEmpty(billId) &&
                   _entries.TryGetValue(billId, out entry) &&
                   entry.Active;
        }

        public int HeldLineCount(string billId)
        {
            Entry entry;
            if (string.IsNullOrEmpty(billId) || !_entries.TryGetValue(billId, out entry) || !entry.Active)
            {
                return 0;
            }

            return entry.Items.Count;
        }

        public bool TryGetHeld(string billId, out IReadOnlyList<TakenItem> items)
        {
            Entry entry;
            if (!string.IsNullOrEmpty(billId) && _entries.TryGetValue(billId, out entry) && entry.Active)
            {
                items = entry.Items;
                return true;
            }

            items = null;
            return false;
        }

        /// <summary>Stores the items taken for the bill's current craft; replaces any previous block.</summary>
        public void Hold(string billId, IReadOnlyList<TakenItem> taken)
        {
            if (string.IsNullOrEmpty(billId))
            {
                return;
            }

            Entry entry;
            if (!_entries.TryGetValue(billId, out entry))
            {
                entry = new Entry();
                _entries[billId] = entry;
            }

            entry.Items.Clear();
            if (taken != null)
            {
                for (var i = 0; i < taken.Count; i++)
                {
                    entry.Items.Add(taken[i]);
                }
            }

            entry.Active = true;
        }

        /// <summary>Drops the held block without refunding (inputs were consumed by a completion).</summary>
        public bool Release(string billId)
        {
            Entry entry;
            if (string.IsNullOrEmpty(billId) || !_entries.TryGetValue(billId, out entry) || !entry.Active)
            {
                return false;
            }

            entry.Active = false;
            entry.Items.Clear();
            return true;
        }

        /// <summary>
        /// Cancel refund: 100% below 10% progress, otherwise 50% floored per line. The held block is
        /// cleared whether or not the refund has any quantity left.
        /// </summary>
        public List<TakenItem> Refund(string billId, float progress01)
        {
            var refund = new List<TakenItem>();
            Entry entry;
            if (string.IsNullOrEmpty(billId) || !_entries.TryGetValue(billId, out entry) || !entry.Active)
            {
                return refund;
            }

            for (var i = 0; i < entry.Items.Count; i++)
            {
                var item = entry.Items[i];
                var qty = RefundQuantity(item.Qty, progress01);
                if (qty <= 0)
                {
                    continue;
                }

                refund.Add(new TakenItem { DefId = item.DefId, Qty = qty, QualityTier = item.QualityTier });
            }

            entry.Active = false;
            entry.Items.Clear();
            return refund;
        }

        /// <summary>
        /// Refunds the held block using the same rule as <see cref="Refund"/>. On refusal, only lines
        /// still owed stay held. The receipt lists the items that remain in the stores.
        /// </summary>
        public bool TryRefundInto(string billId, float progress01, ICraftStores stores, List<TakenItem> refunded)
        {
            refunded.Clear();
            if (!TryGetHeld(billId, out var held))
            {
                return true;
            }

            for (var i = 0; i < held.Count; i++)
            {
                var item = held[i];
                item.Qty = RefundQuantity(item.Qty, progress01);
                if (item.Qty <= 0)
                {
                    continue;
                }

                if (stores.TryAdd(item.DefId, item.Qty, item.QualityTier))
                {
                    refunded.Add(item);
                    continue;
                }

                if (TakeBack(stores, refunded))
                {
                    refunded.Clear();
                }
                else
                {
                    _entries[billId].Items.RemoveRange(0, i);
                }
                return false;
            }

            Release(billId);
            return true;
        }

        private static int RefundQuantity(int quantity, float progress01)
        {
            return progress01 < 0.10f ? quantity : (int)Math.Floor(quantity * 0.5f);
        }

        // shortcut: the take-back is by def id, so it may pick a same-def stack of another quality tier; add a
        // CanAdd seam to ICraftStores if tier swaps ever matter.
        internal static bool TakeBack(ICraftStores stores, List<TakenItem> added,
            List<IngredientLine> lines = null, List<TakenItem> taken = null)
        {
            if (added.Count == 0)
            {
                return true;
            }

            lines ??= new List<IngredientLine>(added.Count);
            lines.Clear();
            for (var i = 0; i < added.Count; i++)
            {
                lines.Add(new IngredientLine { DefId = added[i].DefId, Qty = added[i].Qty });
            }

            taken ??= new List<TakenItem>(added.Count);
            taken.Clear();
            return stores.TryTakeAll(lines, taken);
        }

        public List<HeldBillState> ToState()
        {
            var state = new List<HeldBillState>();
            foreach (var pair in _entries)
            {
                if (!pair.Value.Active)
                {
                    continue;
                }

                var block = new HeldBillState { BillId = pair.Key };
                block.Items.AddRange(pair.Value.Items);
                state.Add(block);
            }

            state.Sort(CompareByBillId);
            return state;
        }

        public void LoadState(IEnumerable<HeldBillState> state)
        {
            Clear();
            if (state == null)
            {
                return;
            }

            foreach (var block in state)
            {
                if (block == null)
                {
                    continue;
                }

                Hold(block.BillId, block.Items);
            }
        }

        public void Clear()
        {
            _entries.Clear();
        }

        private static int CompareByBillId(HeldBillState left, HeldBillState right)
        {
            return string.CompareOrdinal(left.BillId, right.BillId);
        }
    }
}
