// All-or-nothing fake store set for the job-handler tests (mirrors the ItemStoreSet contract).
using System;
using System.Collections.Generic;
using System.Text;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class FakeCraftStores : ICraftStores
    {
        private sealed class Entry
        {
            public int Qty;
            public int QualityTier;
            public readonly List<string> Tags = new List<string>();
        }

        private readonly Dictionary<string, Entry> _items = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public bool AllowTake = true;
        public string FailAddDefId;
        public int TakeCalls;
        public int AddCalls;
        public int AddTotalQty;

        public void Seed(string defId, int qty, int qualityTier, params string[] tags)
        {
            var entry = new Entry { Qty = qty, QualityTier = qualityTier };
            if (tags != null)
            {
                for (var i = 0; i < tags.Length; i++)
                {
                    entry.Tags.Add(tags[i]);
                }
            }

            _items[defId] = entry;
        }

        public bool CanTakeAll(IReadOnlyList<IngredientLine> lines)
        {
            return BuildPlan(lines) != null;
        }

        public bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
        {
            TakeCalls++;
            if (!AllowTake)
            {
                return false;
            }

            var plan = BuildPlan(lines);
            if (plan == null)
            {
                return false;
            }

            var emptied = new List<string>();
            foreach (var pair in plan)
            {
                var entry = _items[pair.Key];
                entry.Qty -= pair.Value;
                taken.Add(new TakenItem { DefId = pair.Key, Qty = pair.Value, QualityTier = entry.QualityTier });
                if (entry.Qty <= 0)
                {
                    emptied.Add(pair.Key);
                }
            }

            for (var i = 0; i < emptied.Count; i++)
            {
                _items.Remove(emptied[i]);
            }

            return true;
        }

        public bool TryAdd(string defId, int qty, int qualityTier)
        {
            AddCalls++;
            if (qty <= 0)
            {
                return true;
            }

            if (string.Equals(defId, FailAddDefId, StringComparison.Ordinal))
            {
                return false;
            }

            Entry entry;
            if (!_items.TryGetValue(defId, out entry))
            {
                entry = new Entry { QualityTier = qualityTier };
                _items[defId] = entry;
            }

            entry.Qty += qty;
            AddTotalQty += qty;
            return true;
        }

        public int CountTag(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return 0;
            }

            var total = 0;
            foreach (var pair in _items)
            {
                if (HasTag(pair.Value, tag))
                {
                    total += pair.Value.Qty;
                }
            }

            return total;
        }

        public int Count(string defId)
        {
            Entry entry;
            return !string.IsNullOrEmpty(defId) && _items.TryGetValue(defId, out entry) ? entry.Qty : 0;
        }

        public string Describe()
        {
            var keys = new List<string>(_items.Keys);
            keys.Sort(StringComparer.Ordinal);
            var builder = new StringBuilder();
            for (var i = 0; i < keys.Count; i++)
            {
                var entry = _items[keys[i]];
                builder.Append(keys[i]);
                builder.Append(':');
                builder.Append(entry.Qty);
                builder.Append(':');
                builder.Append(entry.QualityTier);
                builder.Append(';');
            }

            return builder.ToString();
        }

        private Dictionary<string, int> BuildPlan(IReadOnlyList<IngredientLine> lines)
        {
            var need = new Dictionary<string, int>(StringComparer.Ordinal);
            if (lines == null)
            {
                return need;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Qty <= 0)
                {
                    return null;
                }

                if (!string.IsNullOrEmpty(line.DefId))
                {
                    AddNeed(need, line.DefId, line.Qty);
                    if (Count(line.DefId) < need[line.DefId])
                    {
                        return null;
                    }

                    continue;
                }

                if (string.IsNullOrEmpty(line.Tag) || !SatisfyTag(need, line.Tag, line.Qty))
                {
                    return null;
                }
            }

            return need;
        }

        private bool SatisfyTag(Dictionary<string, int> need, string tag, int required)
        {
            var remaining = required;
            foreach (var pair in _items)
            {
                if (!HasTag(pair.Value, tag))
                {
                    continue;
                }

                int already;
                var taken = need.TryGetValue(pair.Key, out already) ? already : 0;
                var available = pair.Value.Qty - taken;
                if (available <= 0)
                {
                    continue;
                }

                var take = available < remaining ? available : remaining;
                need[pair.Key] = taken + take;
                remaining -= take;
                if (remaining == 0)
                {
                    return true;
                }
            }

            return remaining == 0;
        }

        private static void AddNeed(Dictionary<string, int> need, string defId, int qty)
        {
            int existing;
            need[defId] = (need.TryGetValue(defId, out existing) ? existing : 0) + qty;
        }

        private static bool HasTag(Entry entry, string tag)
        {
            for (var i = 0; i < entry.Tags.Count; i++)
            {
                if (string.Equals(entry.Tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
