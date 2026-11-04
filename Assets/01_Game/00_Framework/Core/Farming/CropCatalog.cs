// crops.json catalog: parses through SocialJson, validates every row, and skips bad rows with a message.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Social;

namespace Zombera.Farming
{
    public sealed class CropCatalog
    {
        private readonly List<CropDef> _all = new List<CropDef>();
        private readonly Dictionary<string, CropDef> _byId = new Dictionary<string, CropDef>(StringComparer.Ordinal);

        public IReadOnlyList<CropDef> All
        {
            get { return _all; }
        }

        public int Count
        {
            get { return _all.Count; }
        }

        public bool TryGet(string id, out CropDef def)
        {
            if (string.IsNullOrEmpty(id))
            {
                def = null;
                return false;
            }

            return _byId.TryGetValue(id, out def);
        }

        public static CropCatalog Parse(string json, List<string> errors)
        {
            var catalog = new CropCatalog();
            var errorList = errors ?? new List<string>();

            SocialJsonValue root;
            string parseError;
            if (!SocialJson.TryParse(json, out root, out parseError))
            {
                errorList.Add("catalog: " + parseError);
                return catalog;
            }

            var rows = ReadRows(root, errorList);
            if (rows == null)
            {
                return catalog;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                catalog.AddRow(rows[i], i, errorList);
            }

            return catalog;
        }

        private static List<SocialJsonValue> ReadRows(SocialJsonValue root, List<string> errors)
        {
            if (root == null)
            {
                errors.Add("catalog: root is null");
                return null;
            }

            if (root.Kind == SocialJsonKind.Array)
            {
                return root.Items;
            }

            if (root.Kind != SocialJsonKind.Object)
            {
                errors.Add("catalog: root must be an object or array");
                return null;
            }

            var crops = root.Get("crops");
            if (crops == null || crops.Kind != SocialJsonKind.Array)
            {
                errors.Add("catalog: missing 'crops' array");
                return null;
            }

            return crops.Items;
        }

        private void AddRow(SocialJsonValue row, int index, List<string> errors)
        {
            var prefix = "crops[" + index.ToString(CultureInfo.InvariantCulture) + "]: ";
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

            if (!TryReadPositive(row, "growthGameDays", out var growthGameDays))
            {
                errors.Add(prefix + "growthGameDays must be a positive number");
                return;
            }

            if (!TryReadPositive(row, "baseYield", out var baseYield))
            {
                errors.Add(prefix + "baseYield must be a positive number");
                return;
            }

            if (!TryReadInt(row, "seedsBack", out var seedsBack) || seedsBack < 0)
            {
                errors.Add(prefix + "seedsBack must be zero or greater");
                return;
            }

            var def = new CropDef(
                id,
                row.GetString("displayName", id),
                row.GetString("seedItemId", "seed_" + id),
                row.GetString("cropItemId", "crop_" + id),
                growthGameDays,
                baseYield,
                seedsBack);

            _byId.Add(def.Id, def);
            _all.Add(def);
        }

        private static bool TryReadPositive(SocialJsonValue row, string key, out int value)
        {
            if (!TryReadInt(row, key, out value))
            {
                return false;
            }

            return value > 0;
        }

        private static bool TryReadInt(SocialJsonValue row, string key, out int value)
        {
            value = 0;
            var number = row.Get(key);
            if (number == null || number.Kind != SocialJsonKind.Number)
            {
                return false;
            }

            value = number.AsInt(0);
            return true;
        }
    }
}
