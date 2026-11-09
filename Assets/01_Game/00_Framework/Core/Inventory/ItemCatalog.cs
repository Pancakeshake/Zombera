using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ItemCatalog
    {
        private readonly Dictionary<string, ItemDef> _defs =
            new Dictionary<string, ItemDef>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _aliases =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ItemDef>> _byTag =
            new Dictionary<string, List<ItemDef>>(StringComparer.Ordinal);

        public ItemCatalog(IEnumerable<ItemDef> defs)
        {
            if (defs == null)
            {
                return;
            }

            foreach (var def in defs)
            {
                if (def != null)
                {
                    Add(def);
                }
            }
        }

        public int Count { get { return _defs.Count; } }
        public IEnumerable<ItemDef> All { get { return _defs.Values; } }

        public bool TryGet(string defId, out ItemDef def)
        {
            if (string.IsNullOrEmpty(defId))
            {
                def = null;
                return false;
            }

            if (_defs.TryGetValue(defId, out def))
            {
                return true;
            }

            if (_aliases.TryGetValue(defId, out var canonicalId) &&
                _defs.TryGetValue(canonicalId, out def))
            {
                return true;
            }

            def = null;
            return false;
        }

        public ItemDef Get(string defId)
        {
            if (TryGet(defId, out var def))
            {
                return def;
            }

            throw new KeyNotFoundException("Unknown item def id: " + (defId ?? "<null>"));
        }

        public IReadOnlyList<ItemDef> ByTag(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return Array.Empty<ItemDef>();
            }

            if (_byTag.TryGetValue(tag, out var cached))
            {
                return cached;
            }

            var list = new List<ItemDef>();
            foreach (var def in _defs.Values)
            {
                if (def.HasTag(tag))
                {
                    list.Add(def);
                }
            }

            _byTag[tag] = list;
            return list;
        }

        public void Add(ItemDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (_defs.ContainsKey(def.Id))
            {
                throw new InvalidOperationException("Duplicate item def id: " + def.Id);
            }

            _defs.Add(def.Id, def);
            _byTag.Clear();
        }

        /// <summary>
        ///     Makes an old <c>_f</c> (or unsuffixed) save id resolve to the one canonical def without
        ///     creating a second catalog entry.
        /// </summary>
        public void AddAlias(string aliasId, string canonicalId)
        {
            if (string.IsNullOrEmpty(aliasId) || string.IsNullOrEmpty(canonicalId)) return;
            if (_defs.ContainsKey(aliasId)) return;

            _aliases[aliasId] = canonicalId;
        }

        public IReadOnlyList<string> Validate()
        {
            var problems = new List<string>();
            foreach (var def in _defs.Values)
            {
                AddProblems(def, problems);
            }

            return problems;
        }

        private static void AddProblems(ItemDef def, List<string> problems)
        {
            if (string.IsNullOrEmpty(def.Id))
            {
                problems.Add("Item def has an empty id.");
            }

            for (var i = 0; i < def.Tags.Count; i++)
            {
                if (string.IsNullOrEmpty(def.Tags[i]))
                {
                    problems.Add("Item def '" + def.Id + "' has an empty tag.");
                }
            }

            if (def.MaxStack < 1)
            {
                problems.Add("Item def '" + def.Id + "' has MaxStack < 1.");
            }

            if (def.Stackable && def.MaxStack < 2)
            {
                problems.Add("Item def '" + def.Id + "' is stackable with MaxStack < 2.");
            }

            if (!string.IsNullOrEmpty(def.WardrobeSlot) &&
                !EquipSlots.TryParse(def.WardrobeSlot, out _))
            {
                problems.Add("Item def '" + def.Id + "' has unknown wardrobe slot '" +
                             def.WardrobeSlot + "'.");
            }
        }
    }
}
