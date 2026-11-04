// Read-only source loaders for `items`: Money's item-values.json, the mat_* references scattered
// across the shipped crafting JSON files, and the active recipe output ids.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public static class ItemSources
    {
        /// <summary>Money's item-values.json: values, weights, stacks and the ids Money itself plans to author.</summary>
        public static void LoadMoney(string path, ItemAssetContext context, List<string> errors)
        {
            string text;
            var readErrors = new List<string>();
            var root = JsonAccess.Object(JsonAccess.ParseFile(path, out readErrors, out text));
            errors.AddRange(readErrors);
            var items = JsonAccess.Array(Value(root, "items"));
            if (items == null)
            {
                errors.Add("Money item-values.json: missing 'items' array");
                return;
            }

            for (var i = 0; i < items.Count; i++)
            {
                var entry = JsonAccess.Object(items[i]);
                var id = JsonAccess.String(entry, "id", "");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (entry.ContainsKey("value"))
                {
                    context.MoneyValues[id] = JsonAccess.Int(entry, "value", 0);
                }

                if (entry.ContainsKey("weight"))
                {
                    context.MoneyWeights[id] = JsonAccess.Number(entry, "weight", 0);
                }

                if (entry.ContainsKey("maxStack"))
                {
                    context.MoneyMaxStacks[id] = JsonAccess.Int(entry, "maxStack", 0);
                }

                var source = JsonAccess.String(entry, "source", "");
                if (!id.StartsWith("mat_", StringComparison.Ordinal)
                    && !string.Equals(source, "crafting", StringComparison.Ordinal))
                {
                    context.MoneyPlannedIds.Add(id);
                }
            }
        }

        /// <summary>Every "mat_*" token referenced by the crafting JSON files.</summary>
        public static HashSet<string> ScanMatReferences(IEnumerable<string> paths, List<string> errors)
        {
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            var regex = new Regex("\"(mat_[a-z0-9_]+)\"", RegexOptions.Compiled);
            foreach (var path in paths)
            {
                if (!File.Exists(path))
                {
                    errors.Add("referenced crafting file not found: " + path);
                    continue;
                }

                var text = File.ReadAllText(path);
                foreach (Match match in regex.Matches(text))
                {
                    referenced.Add(match.Groups[1].Value);
                }
            }

            return referenced;
        }

        private static object Value(Dictionary<string, object> obj, string key)
        {
            object raw;
            return obj != null && obj.TryGetValue(key, out raw) ? raw : null;
        }

        /// <summary>Every defId produced by an active recipe in recipes.json.</summary>
        public static HashSet<string> LoadRecipeOutputIds(string path, List<string> errors)
        {
            var outputs = new HashSet<string>(StringComparer.Ordinal);
            string text;
            var readErrors = new List<string>();
            var root = JsonAccess.Object(JsonAccess.ParseFile(path, out readErrors, out text));
            errors.AddRange(readErrors);
            var recipes = JsonAccess.Array(Value(root, "recipes"));
            if (recipes == null)
            {
                errors.Add("recipes.json: missing 'recipes' array");
                return outputs;
            }

            for (var i = 0; i < recipes.Count; i++)
            {
                var recipe = JsonAccess.Object(recipes[i]);
                var lines = JsonAccess.Array(Value(recipe, "outputs"));
                if (lines == null)
                {
                    continue;
                }

                for (var o = 0; o < lines.Count; o++)
                {
                    var defId = JsonAccess.String(JsonAccess.Object(lines[o]), "defId", "");
                    if (!string.IsNullOrEmpty(defId))
                    {
                        outputs.Add(defId);
                    }
                }
            }

            return outputs;
        }
    }
}
