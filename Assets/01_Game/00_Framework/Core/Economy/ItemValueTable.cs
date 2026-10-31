// defId -> value/category, loaded from a flat JSON string. No Unity APIs, no System.Text.Json.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed class ItemValueTable
    {
        private readonly Dictionary<string, ItemValue> _byId;
        private readonly string[] _sortedIds;

        private ItemValueTable(Dictionary<string, ItemValue> byId)
        {
            _byId = byId;
            _sortedIds = new string[byId.Count];
            byId.Keys.CopyTo(_sortedIds, 0);
            Array.Sort(_sortedIds, StringComparer.Ordinal);
        }

        public int Count
        {
            get { return _byId.Count; }
        }

        public IReadOnlyList<string> Ids
        {
            get { return _sortedIds; }
        }

        public bool TryGet(string defId, out ItemValue value)
        {
            value = default;
            return defId != null && _byId.TryGetValue(defId, out value);
        }

        public ItemValue Get(string defId)
        {
            if (defId != null && _byId.TryGetValue(defId, out var value))
            {
                return value;
            }

            throw new KeyNotFoundException("Item value not found: " + (defId ?? "<null>"));
        }

        public bool Contains(string defId)
        {
            return defId != null && _byId.ContainsKey(defId);
        }

        public static ItemValueTable Parse(string json)
        {
            var root = EconomyJson.Parse(json);
            if (root.Kind != EconomyJsonKind.Object)
            {
                throw new FormatException("item-values: root must be an object.");
            }

            if (!root.TryGetMember("items", out var items) || items.Kind != EconomyJsonKind.Array)
            {
                throw new FormatException("item-values: 'items' array is required.");
            }

            var byId = new Dictionary<string, ItemValue>(items.Array.Count, StringComparer.Ordinal);
            for (var i = 0; i < items.Array.Count; i++)
            {
                var item = ParseItem(items.Array[i], i);
                if (byId.ContainsKey(item.DefId))
                {
                    throw new FormatException("item-values: duplicate id '" + item.DefId + "'.");
                }

                byId.Add(item.DefId, item);
            }

            return new ItemValueTable(byId);
        }

        public static ItemValueTable FromValues(IReadOnlyList<ItemValue> values)
        {
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            var byId = new Dictionary<string, ItemValue>(values.Count, StringComparer.Ordinal);
            for (var i = 0; i < values.Count; i++)
            {
                var value = values[i];
                if (string.IsNullOrEmpty(value.DefId))
                {
                    throw new FormatException("item-values: empty id.");
                }

                if (byId.ContainsKey(value.DefId))
                {
                    throw new FormatException("item-values: duplicate id '" + value.DefId + "'.");
                }

                byId.Add(value.DefId, value);
            }

            return new ItemValueTable(byId);
        }

        private static ItemValue ParseItem(EconomyJsonValue node, int index)
        {
            if (node.Kind != EconomyJsonKind.Object)
            {
                throw new FormatException("item-values: item " + index + " is not an object.");
            }

            var defId = RequireString(node, "id");
            var category = ParseCategory(RequireString(node, "category"));
            var value = RequireNumber(node, "value");
            var isNew = OptionalBool(node, "new");
            var display = OptionalString(node, "display", defId);
            var weight = OptionalNumber(node, "weight", 0.0);
            var maxStack = OptionalInt(node, "maxStack", 1);
            var source = OptionalString(node, "source", "base");
            return new ItemValue(defId, category, value, isNew, display, weight, maxStack, source);
        }

        public static ItemCategory ParseCategory(string text)
        {
            switch (text)
            {
                case "Generic":
                    return ItemCategory.Generic;
                case "Food":
                    return ItemCategory.Food;
                case "Vitamin":
                    return ItemCategory.Vitamin;
                case "Medical":
                    return ItemCategory.Medical;
                case "Weapon":
                    return ItemCategory.Weapon;
                case "Ammo":
                    return ItemCategory.Ammo;
                case "Material":
                    return ItemCategory.Material;
                case "Currency":
                    return ItemCategory.Currency;
                default:
                    throw new FormatException("item-values: unknown category '" + text + "'.");
            }
        }

        private static string RequireString(EconomyJsonValue node, string key)
        {
            if (!node.TryGetMember(key, out var member) || member.Kind != EconomyJsonKind.String)
            {
                throw new FormatException("item-values: '" + key + "' must be a string.");
            }

            return member.StringValue;
        }

        private static double RequireNumber(EconomyJsonValue node, string key)
        {
            if (!node.TryGetMember(key, out var member) || member.Kind != EconomyJsonKind.Number)
            {
                throw new FormatException("item-values: '" + key + "' must be a number.");
            }

            return member.NumberValue;
        }

        private static string OptionalString(EconomyJsonValue node, string key, string fallback)
        {
            if (!node.TryGetMember(key, out var member) || member.Kind != EconomyJsonKind.String)
            {
                return fallback;
            }

            return member.StringValue;
        }

        private static double OptionalNumber(EconomyJsonValue node, string key, double fallback)
        {
            if (!node.TryGetMember(key, out var member) || member.Kind != EconomyJsonKind.Number)
            {
                return fallback;
            }

            return member.NumberValue;
        }

        private static int OptionalInt(EconomyJsonValue node, string key, int fallback)
        {
            if (!node.TryGetMember(key, out var member) || member.Kind != EconomyJsonKind.Number)
            {
                return fallback;
            }

            return (int)member.NumberValue;
        }

        private static bool OptionalBool(EconomyJsonValue node, string key)
        {
            return node.TryGetMember(key, out var member)
                && member.Kind == EconomyJsonKind.Bool
                && member.BoolValue;
        }
    }
}
