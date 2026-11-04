// livestock.json catalog: species daily needs and product rates plus the feed item conversions.
// Parsed through SocialJson; bad rows are reported and skipped the same way ButcheryTable does it.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace Zombera.Farming
{
    public sealed class LivestockCatalog
    {
        private readonly List<LivestockSpecies> _all = new List<LivestockSpecies>();
        private readonly List<LivestockFeed> _feeds = new List<LivestockFeed>();
        private readonly Dictionary<string, LivestockSpecies> _byId = new Dictionary<string, LivestockSpecies>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _kgByItem = new Dictionary<string, float>(StringComparer.Ordinal);

        public IReadOnlyList<LivestockSpecies> All
        {
            get { return _all; }
        }

        public IReadOnlyList<LivestockFeed> Feeds
        {
            get { return _feeds; }
        }

        public int Count
        {
            get { return _all.Count; }
        }

        public bool TryGet(string speciesId, out LivestockSpecies species)
        {
            if (string.IsNullOrEmpty(speciesId))
            {
                species = null;
                return false;
            }

            return _byId.TryGetValue(speciesId, out species);
        }

        public bool TryGetFeedKg(string itemId, out float kg)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                kg = 0f;
                return false;
            }

            return _kgByItem.TryGetValue(itemId, out kg);
        }

        public static LivestockCatalog Parse(string json, List<string> errors)
        {
            var catalog = new LivestockCatalog();
            var errorList = errors ?? new List<string>();

            SocialJsonValue root;
            string parseError;
            if (!SocialJson.TryParse(json, out root, out parseError))
            {
                errorList.Add("livestock: " + parseError);
                return catalog;
            }

            if (root == null)
            {
                errorList.Add("livestock: root is null");
                return catalog;
            }

            if (root.Kind != SocialJsonKind.Object)
            {
                errorList.Add("livestock: root must be an object");
                return catalog;
            }

            var speciesRows = ReadArray(root, "species", errorList);
            if (speciesRows != null)
            {
                for (var i = 0; i < speciesRows.Count; i++)
                {
                    catalog.AddSpeciesRow(speciesRows[i], i, errorList);
                }
            }

            var feedRows = ReadArray(root, "feeds", errorList);
            if (feedRows != null)
            {
                for (var i = 0; i < feedRows.Count; i++)
                {
                    catalog.AddFeedRow(feedRows[i], i, errorList);
                }
            }

            return catalog;
        }

        private static List<SocialJsonValue> ReadArray(SocialJsonValue root, string name, List<string> errors)
        {
            var node = root.Get(name);
            if (node == null || node.Kind != SocialJsonKind.Array)
            {
                errors.Add("livestock: missing '" + name + "' array");
                return null;
            }

            return node.Items ?? new List<SocialJsonValue>();
        }

        private void AddSpeciesRow(SocialJsonValue row, int index, List<string> errors)
        {
            var prefix = "species[" + index + "]: ";
            if (row == null || row.Kind != SocialJsonKind.Object)
            {
                errors.Add(prefix + "must be an object");
                return;
            }

            var id = row.GetString("species", null);
            if (string.IsNullOrEmpty(id))
            {
                errors.Add(prefix + "species is required");
                return;
            }

            if (_byId.ContainsKey(id))
            {
                errors.Add(prefix + "duplicate species '" + id + "'");
                return;
            }

            if (!TryReadFloat(row, "feedKgPerDay", out var feedKgPerDay) || feedKgPerDay < 0f)
            {
                errors.Add(prefix + "feedKgPerDay must be zero or greater");
                return;
            }

            if (!TryReadFloat(row, "waterLPerDay", out var waterLPerDay) || waterLPerDay < 0f)
            {
                errors.Add(prefix + "waterLPerDay must be zero or greater");
                return;
            }

            if (!TryReadFloat(row, "perDay", out var perDay) || perDay < 0f)
            {
                errors.Add(prefix + "perDay must be zero or greater");
                return;
            }

            var product = row.GetString("product", string.Empty);
            var def = new LivestockSpecies(id, feedKgPerDay, waterLPerDay, product, perDay);
            _byId.Add(def.Id, def);
            _all.Add(def);
        }

        private void AddFeedRow(SocialJsonValue row, int index, List<string> errors)
        {
            var prefix = "feeds[" + index + "]: ";
            if (row == null || row.Kind != SocialJsonKind.Object)
            {
                errors.Add(prefix + "must be an object");
                return;
            }

            var itemId = row.GetString("itemId", null);
            if (string.IsNullOrEmpty(itemId))
            {
                errors.Add(prefix + "itemId is required");
                return;
            }

            if (_kgByItem.ContainsKey(itemId))
            {
                errors.Add(prefix + "duplicate itemId '" + itemId + "'");
                return;
            }

            if (!TryReadFloat(row, "kg", out var kg) || kg <= 0f)
            {
                errors.Add(prefix + "kg must be greater than zero");
                return;
            }

            var def = new LivestockFeed(itemId, kg);
            _kgByItem.Add(def.ItemId, def.Kg);
            _feeds.Add(def);
        }

        private static bool TryReadFloat(SocialJsonValue row, string key, out float value)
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
