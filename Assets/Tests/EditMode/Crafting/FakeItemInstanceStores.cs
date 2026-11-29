// C6 test double: one bag with real instance identity, so repair/salvage/trap tests exercise the same
// ICraftStores + IItemInstances pair the gameplay adapter supplies.
using System;
using System.Collections.Generic;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class FakeItemInstanceStores : ICraftStores, IItemInstances
    {
        public sealed class Entry
        {
            public long Id;
            public string DefId = string.Empty;
            public int Qty;
            public int Tier = 1;
            public float Condition = 1f;
            public float MaxCondition = 1f;
            public readonly List<string> Tags = new List<string>();
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private long _nextId = 1L;

        public int CountEntries
        {
            get { return _entries.Count; }
        }

        public Entry Seed(
            string defId,
            int qty,
            int tier = 1,
            float condition = 1f,
            float maxCondition = 1f,
            params string[] tags)
        {
            var entry = new Entry
            {
                Id = _nextId++,
                DefId = defId,
                Qty = qty,
                Tier = tier,
                Condition = condition,
                MaxCondition = maxCondition
            };
            if (tags != null)
            {
                entry.Tags.AddRange(tags);
            }

            _entries.Add(entry);
            return entry;
        }

        public bool Contains(long instanceId)
        {
            return Find(instanceId) != null;
        }

        public bool CanTakeAll(IReadOnlyList<IngredientLine> lines)
        {
            return Simulate(lines, null);
        }

        public bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
        {
            return Simulate(lines, taken);
        }

        public bool TryAdd(string defId, int qty, int qualityTier)
        {
            if (qty <= 0 || string.IsNullOrEmpty(defId))
            {
                return false;
            }

            Seed(defId, qty, qualityTier);
            return true;
        }

        public int Count(string defId)
        {
            var total = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].DefId, defId, StringComparison.Ordinal))
                {
                    total += _entries[i].Qty;
                }
            }

            return total;
        }

        public int CountTag(string tag)
        {
            var total = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Tags.Contains(tag))
                {
                    total += _entries[i].Qty;
                }
            }

            return total;
        }

        public bool TryGetInstance(long instanceId, out ItemInstanceState instance)
        {
            return Describe(Find(instanceId), out instance);
        }

        public bool TryFindInstance(string defId, out ItemInstanceState instance)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].DefId, defId, StringComparison.Ordinal) && _entries[i].Qty > 0)
                {
                    return Describe(_entries[i], out instance);
                }
            }

            instance = default;
            return false;
        }

        public bool TryFindInstanceWithTag(string tag, out ItemInstanceState instance)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Qty > 0 && _entries[i].Tags.Contains(tag))
                {
                    return Describe(_entries[i], out instance);
                }
            }

            instance = default;
            return false;
        }

        public bool TryTakeInstance(long instanceId, int quantity, out ItemInstanceState taken)
        {
            var entry = Find(instanceId);
            if (entry == null || quantity <= 0 || entry.Qty < quantity)
            {
                taken = default;
                return false;
            }

            Describe(entry, out taken);
            taken.Quantity = quantity;
            entry.Qty -= quantity;
            if (entry.Qty == 0)
            {
                _entries.Remove(entry);
            }

            return true;
        }

        public bool TrySetCondition(long instanceId, float condition, float maxCondition)
        {
            var entry = Find(instanceId);
            if (entry == null)
            {
                return false;
            }

            entry.Condition = condition;
            entry.MaxCondition = maxCondition;
            return true;
        }

        private Entry Find(long instanceId)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id == instanceId)
                {
                    return _entries[i];
                }
            }

            return null;
        }

        private bool Simulate(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
        {
            var qty = new int[_entries.Count];
            for (var i = 0; i < _entries.Count; i++)
            {
                qty[i] = _entries[i].Qty;
            }

            var scratch = new List<TakenItem>();
            if (!Apply(lines, qty, scratch))
            {
                return false;
            }

            if (taken == null)
            {
                return true;
            }

            for (var i = 0; i < scratch.Count; i++)
            {
                taken.Add(scratch[i]);
            }

            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i].Qty = qty[i];
            }

            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].Qty <= 0)
                {
                    _entries.RemoveAt(i);
                }
            }

            return true;
        }

        private bool Apply(IReadOnlyList<IngredientLine> lines, int[] qty, List<TakenItem> taken)
        {
            if (lines == null)
            {
                return true;
            }

            for (var l = 0; l < lines.Count; l++)
            {
                var line = lines[l];
                var remaining = line.Qty;
                for (var i = 0; i < _entries.Count && remaining > 0; i++)
                {
                    var entry = _entries[i];
                    if (!Matches(entry, line))
                    {
                        continue;
                    }

                    var take = qty[i] < remaining ? qty[i] : remaining;
                    if (take <= 0)
                    {
                        continue;
                    }

                    qty[i] -= take;
                    remaining -= take;
                    taken.Add(TakenItem.Create(entry.DefId, take, entry.Tier));
                }

                if (remaining > 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Matches(Entry entry, IngredientLine line)
        {
            return line.UsesTag ? entry.Tags.Contains(line.Tag) : entry.DefId == line.DefId;
        }

        private static bool Describe(Entry entry, out ItemInstanceState instance)
        {
            if (entry == null)
            {
                instance = default;
                return false;
            }

            instance = new ItemInstanceState
            {
                InstanceId = entry.Id,
                DefId = entry.DefId,
                Tags = entry.Tags,
                Quantity = entry.Qty,
                Condition = entry.Condition,
                MaxCondition = entry.MaxCondition,
                QualityTier = entry.Tier
            };
            return true;
        }
    }
}
