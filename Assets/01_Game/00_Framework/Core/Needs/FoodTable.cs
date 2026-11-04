// foods.json: item id to kcal and water, with its parser and the meal-quality scaling rule.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace Zombera.Needs
{
    public struct FoodValue
    {
        public string Id;
        public float Kcal;
        public float WaterL;
        public bool Dirty;

        public FoodValue(string id, float kcal, float waterL, bool dirty)
        {
            Id = id ?? string.Empty;
            Kcal = kcal;
            WaterL = waterL;
            Dirty = dirty;
        }

        public FoodValue WithMealQuality(float mult)
        {
            return new FoodValue(Id, Kcal * mult, WaterL, Dirty);
        }
    }

    public sealed class FoodTable
    {
        private readonly List<FoodValue> _all = new List<FoodValue>();
        private readonly Dictionary<string, FoodValue> _byId = new Dictionary<string, FoodValue>(StringComparer.Ordinal);

        public IReadOnlyList<FoodValue> All
        {
            get { return _all; }
        }

        public int Count
        {
            get { return _all.Count; }
        }

        public bool TryGet(string id, out FoodValue value)
        {
            if (string.IsNullOrEmpty(id))
            {
                value = default;
                return false;
            }

            return _byId.TryGetValue(id, out value);
        }

        public static FoodTable Parse(string json, List<string> errors)
        {
            var table = new FoodTable();
            var errorList = errors ?? new List<string>();

            SocialJsonValue root;
            string parseError;
            if (!SocialJson.TryParse(json, out root, out parseError))
            {
                errorList.Add("foods: " + parseError);
                return table;
            }

            var rows = ReadRows(root, errorList);
            if (rows == null)
            {
                return table;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                table.AddRow(rows[i], i, errorList);
            }

            return table;
        }

        private static List<SocialJsonValue> ReadRows(SocialJsonValue root, List<string> errors)
        {
            if (root == null)
            {
                errors.Add("foods: root is null");
                return null;
            }

            if (root.Kind == SocialJsonKind.Array)
            {
                return root.Items;
            }

            if (root.Kind != SocialJsonKind.Object)
            {
                errors.Add("foods: root must be an object or array");
                return null;
            }

            var foods = root.Get("foods");
            if (foods == null || foods.Kind != SocialJsonKind.Array)
            {
                errors.Add("foods: missing 'foods' array");
                return null;
            }

            return foods.Items;
        }

        private void AddRow(SocialJsonValue row, int index, List<string> errors)
        {
            var prefix = "foods[" + index + "]: ";
            if (row == null || row.Kind != SocialJsonKind.Object)
            {
                errors.Add(prefix + "must be an object");
                return;
            }

            var id = row.GetString("id", null);
            if (string.IsNullOrEmpty(id))
            {
                errors.Add(prefix + "id is required");
                return;
            }

            if (_byId.ContainsKey(id))
            {
                errors.Add(prefix + "duplicate id '" + id + "'");
                return;
            }

            if (!TryReadNumber(row, "kcal", out var kcal) || kcal < 0f)
            {
                errors.Add(prefix + "kcal must be zero or greater");
                return;
            }

            if (!TryReadNumber(row, "waterL", out var waterL) || waterL < 0f)
            {
                errors.Add(prefix + "waterL must be zero or greater");
                return;
            }

            var dirty = false;
            var dirtyNode = row.Get("dirty");
            if (dirtyNode != null)
            {
                if (dirtyNode.Kind != SocialJsonKind.Bool)
                {
                    errors.Add(prefix + "dirty must be true or false");
                    return;
                }

                dirty = dirtyNode.BoolValue;
            }

            var value = new FoodValue(id, kcal, waterL, dirty);
            _byId.Add(id, value);
            _all.Add(value);
        }

        private static bool TryReadNumber(SocialJsonValue row, string key, out float value)
        {
            value = 0f;
            var node = row.Get(key);
            if (node == null || node.Kind != SocialJsonKind.Number)
            {
                return false;
            }

            value = node.AsFloat(0f);
            return true;
        }
    }
}
