// JSON catalog read/write + validation (PLAN.md §4/§15). Dependency-free so the same text parses offline.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Crafting
{
    public sealed partial class RecipeCatalog
    {
        private readonly List<RecipeDef> _all = new List<RecipeDef>();
        private readonly Dictionary<string, RecipeDef> _byId = new Dictionary<string, RecipeDef>(StringComparer.Ordinal);

        public IReadOnlyList<RecipeDef> All
        {
            get { return _all; }
        }

        public int Count
        {
            get { return _all.Count; }
        }

        public bool TryGet(string recipeId, out RecipeDef recipe)
        {
            if (!string.IsNullOrEmpty(recipeId))
            {
                return _byId.TryGetValue(recipeId, out recipe);
            }

            recipe = null;
            return false;
        }

        public static RecipeCatalog Parse(string json, out List<string> errors)
        {
            errors = new List<string>();
            var catalog = new RecipeCatalog();
            if (string.IsNullOrEmpty(json))
            {
                errors.Add("catalog: JSON is empty");
                return catalog;
            }

            object root;
            try
            {
                root = MiniJson.Parse(json);
            }
            catch (MiniJsonException exception)
            {
                errors.Add("catalog: " + exception.Message);
                return catalog;
            }

            var rootObject = root as Dictionary<string, object>;
            if (rootObject == null)
            {
                errors.Add("catalog: root must be an object");
                return catalog;
            }

            object rawRecipes;
            var recipeArray = rootObject.TryGetValue("recipes", out rawRecipes)
                ? rawRecipes as List<object>
                : null;
            if (recipeArray == null)
            {
                errors.Add("catalog: missing 'recipes' array");
                return catalog;
            }

            var pacing = ReadXpPacing(rootObject, errors);
            var trivialFalloffEnabled = ReadTrivialFalloffEnabled(rootObject, errors);
            for (var i = 0; i < recipeArray.Count; i++)
            {
                AddRecipe(catalog, recipeArray[i], i, pacing, trivialFalloffEnabled, errors);
            }

            return catalog;
        }

        /// <summary>Money Trade export: recipeId, [defId|tag, qty] inputs, [defId, qty, qualityMode] outputs.</summary>
        public string ToExportJson()
        {
            var builder = new StringBuilder(256);
            builder.Append("{\"version\":1,\"recipes\":[");
            for (var i = 0; i < _all.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                AppendExportRecipe(builder, _all[i]);
            }

            builder.Append("]}");
            return builder.ToString();
        }

        private static void AddRecipe(
            RecipeCatalog catalog,
            object rawRecipe,
            int index,
            Dictionary<string, float> pacing,
            bool trivialFalloffEnabled,
            List<string> errors)
        {
            var recipeObject = rawRecipe as Dictionary<string, object>;
            if (recipeObject == null)
            {
                errors.Add("recipes[" + index.ToString(CultureInfo.InvariantCulture) + "]: must be an object");
                return;
            }

            var recipe = ParseRecipe(recipeObject, index, pacing, trivialFalloffEnabled, errors);
            if (recipe == null)
            {
                return;
            }

            if (catalog._byId.ContainsKey(recipe.Id))
            {
                errors.Add("recipes[" + index.ToString(CultureInfo.InvariantCulture) + "]: duplicate id '" + recipe.Id + "'");
                return;
            }

            catalog._byId[recipe.Id] = recipe;
            catalog._all.Add(recipe);
        }

        private static RecipeDef ParseRecipe(
            Dictionary<string, object> obj,
            int index,
            Dictionary<string, float> pacing,
            bool trivialFalloffEnabled,
            List<string> errors)
        {
            var id = ReadString(obj, "id", null, "recipes[" + index + "]: ", errors);
            var prefix = string.IsNullOrEmpty(id)
                ? "recipes[" + index.ToString(CultureInfo.InvariantCulture) + "]: "
                : id + ": ";
            if (string.IsNullOrEmpty(id))
            {
                errors.Add(prefix + "id is required");
                return null;
            }

            var recipe = new RecipeDef { Id = id };
            recipe.DisplayName = ReadString(obj, "displayName", "", prefix, errors);
            recipe.SkillKey = ReadSkillKey(obj, prefix, errors);
            recipe.XpPacing = ResolveXpPacing(pacing, recipe.SkillKey);
            recipe.TrivialFalloffEnabled = trivialFalloffEnabled;
            recipe.Category = ReadCategory(obj, prefix, errors);
            recipe.QualityMode = ReadQualityMode(obj, prefix, errors);
            recipe.Discovery = ReadDiscovery(obj, prefix, errors);
            recipe.Inputs = ReadInputs(obj, prefix, errors);
            recipe.Tools = ReadTools(obj, prefix, errors);
            recipe.Outputs = ReadOutputs(obj, prefix, errors);
            recipe.Station = ReadStation(obj, prefix, errors);
            recipe.WorkMinutes = (float)ReadNumber(obj, "workMinutes", 0d, prefix, errors);
            recipe.MinLevel = (int)Math.Round(ReadNumber(obj, "minLevel", 0d, prefix, errors), MidpointRounding.AwayFromZero);
            recipe.XpBase = (float)ReadNumber(obj, "xpBase", 0d, prefix, errors);
            recipe.NoiseRadius = (float)ReadNumber(obj, "noiseRadius", 0d, prefix, errors);
            recipe.RepairOf = ReadRepairTags(obj, prefix, errors);

            ValidateRecipe(recipe, prefix, errors);
            return recipe;
        }

        private static void ValidateRecipe(RecipeDef recipe, string prefix, List<string> errors)
        {
            if (recipe.Inputs.Count == 0)
            {
                errors.Add(prefix + "inputs must not be empty");
            }

            if (recipe.Outputs.Count == 0 && !recipe.IsRepair)
            {
                errors.Add(prefix + "outputs must not be empty");
            }

            var stationType = recipe.Station.TypeId;
            if (!StationTypes.IsKnown(stationType))
            {
                errors.Add(prefix + "unknown station typeId '" + (stationType ?? "") + "'");
            }

            if (recipe.Station.MinTier < 1 || recipe.Station.MinTier > 3)
            {
                errors.Add(prefix + "station minTier must be 1..3");
            }
            else if (recipe.Station.MinTier > 1 && !IsTieredStation(stationType))
            {
                errors.Add(prefix + "station minTier > 1 is only allowed for workbench/forge");
            }

            if (recipe.MinLevel < 0 || recipe.MinLevel > 100)
            {
                errors.Add(prefix + "minLevel must be 0..100");
            }

            if (recipe.WorkMinutes <= 0f)
            {
                errors.Add(prefix + "workMinutes must be > 0");
            }
        }

        private static bool IsTieredStation(string typeId)
        {
            return string.Equals(typeId, StationTypes.Workbench, StringComparison.Ordinal) ||
                   string.Equals(typeId, StationTypes.Forge, StringComparison.Ordinal);
        }

        private static List<IngredientLine> ReadInputs(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var lines = new List<IngredientLine>();
            var array = ReadArray(obj, "inputs", prefix, errors);
            if (array == null)
            {
                return lines;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var lineObject = array[i] as Dictionary<string, object>;
                var linePrefix = prefix + "inputs[" + i.ToString(CultureInfo.InvariantCulture) + "]: ";
                if (lineObject == null)
                {
                    errors.Add(linePrefix + "must be an object");
                    continue;
                }

                var defId = ReadString(lineObject, "defId", null, linePrefix, errors);
                var tag = ReadString(lineObject, "tag", null, linePrefix, errors);
                var qty = (int)Math.Round(ReadNumber(lineObject, "qty", 0d, linePrefix, errors), MidpointRounding.AwayFromZero);
                ValidateIngredient(defId, tag, qty, linePrefix, errors);
                lines.Add(new IngredientLine { DefId = defId, Tag = tag, Qty = qty });
            }

            return lines;
        }

        private static void ValidateIngredient(string defId, string tag, int qty, string prefix, List<string> errors)
        {
            var hasDef = !string.IsNullOrEmpty(defId);
            var hasTag = !string.IsNullOrEmpty(tag);
            if (hasDef && hasTag)
            {
                errors.Add(prefix + "both defId and tag are set");
            }
            else if (!hasDef && !hasTag)
            {
                errors.Add(prefix + "neither defId nor tag is set");
            }

            if (qty <= 0)
            {
                errors.Add(prefix + "qty must be > 0");
            }
        }

        private static List<ToolLine> ReadTools(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var lines = new List<ToolLine>();
            var array = ReadArray(obj, "tools", prefix, errors);
            if (array == null)
            {
                return lines;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var lineObject = array[i] as Dictionary<string, object>;
                var linePrefix = prefix + "tools[" + i.ToString(CultureInfo.InvariantCulture) + "]: ";
                if (lineObject == null)
                {
                    errors.Add(linePrefix + "must be an object");
                    continue;
                }

                var tag = ReadString(lineObject, "tag", "", linePrefix, errors);
                var tier = (int)Math.Round(ReadNumber(lineObject, "minTier", 0d, linePrefix, errors), MidpointRounding.AwayFromZero);
                lines.Add(new ToolLine { Tag = tag, MinTier = tier });
            }

            return lines;
        }

        private static List<OutputLine> ReadOutputs(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var lines = new List<OutputLine>();
            var array = ReadArray(obj, "outputs", prefix, errors);
            if (array == null)
            {
                return lines;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var lineObject = array[i] as Dictionary<string, object>;
                var linePrefix = prefix + "outputs[" + i.ToString(CultureInfo.InvariantCulture) + "]: ";
                if (lineObject == null)
                {
                    errors.Add(linePrefix + "must be an object");
                    continue;
                }

                var defId = ReadString(lineObject, "defId", "", linePrefix, errors);
                var qty = (int)Math.Round(ReadNumber(lineObject, "qty", 0d, linePrefix, errors), MidpointRounding.AwayFromZero);
                if (string.IsNullOrEmpty(defId))
                {
                    errors.Add(linePrefix + "defId is required");
                }

                if (qty <= 0)
                {
                    errors.Add(linePrefix + "qty must be > 0");
                }

                lines.Add(new OutputLine { DefId = defId, Qty = qty });
            }

            return lines;
        }

        private static StationReq ReadStation(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            object raw;
            if (!obj.TryGetValue("station", out raw) || raw == null)
            {
                return StationReq.Hand;
            }

            var stationObject = raw as Dictionary<string, object>;
            if (stationObject == null)
            {
                errors.Add(prefix + "field 'station' must be an object");
                return StationReq.Hand;
            }

            var typeId = ReadString(stationObject, "typeId", StationTypes.None, prefix + "station: ", errors);
            var tier = (int)Math.Round(ReadNumber(stationObject, "minTier", 1d, prefix + "station: ", errors), MidpointRounding.AwayFromZero);
            return new StationReq { TypeId = typeId, MinTier = tier };
        }

        private static List<string> ReadRepairTags(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            var tags = new List<string>();
            object raw;
            if (!obj.TryGetValue("repairOf", out raw) || raw == null)
            {
                return tags;
            }

            var text = raw as string;
            if (text != null)
            {
                AddSplitTags(text, tags);
                return tags;
            }

            var array = raw as List<object>;
            if (array == null)
            {
                errors.Add(prefix + "field 'repairOf' must be a string or string array");
                return tags;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var tag = array[i] as string;
                if (!string.IsNullOrEmpty(tag))
                {
                    tags.Add(tag.Trim());
                }
            }

            return tags;
        }

        private static void AddSplitTags(string text, List<string> tags)
        {
            var parts = text.Split('|');
            for (var i = 0; i < parts.Length; i++)
            {
                var trimmed = parts[i].Trim();
                if (trimmed.Length > 0)
                {
                    tags.Add(trimmed);
                }
            }
        }

        private static List<object> ReadArray(Dictionary<string, object> obj, string key, string prefix, List<string> errors)
        {
            object raw;
            if (!obj.TryGetValue(key, out raw) || raw == null)
            {
                return null;
            }

            var array = raw as List<object>;
            if (array == null)
            {
                errors.Add(prefix + "field '" + key + "' must be an array");
            }

            return array;
        }

        private static string ReadString(
            Dictionary<string, object> obj,
            string key,
            string fallback,
            string prefix,
            List<string> errors)
        {
            object raw;
            if (!obj.TryGetValue(key, out raw) || raw == null)
            {
                return fallback;
            }

            var text = raw as string;
            if (text == null)
            {
                errors.Add(prefix + "field '" + key + "' must be a string");
                return fallback;
            }

            return text;
        }

        private static double ReadNumber(
            Dictionary<string, object> obj,
            string key,
            double fallback,
            string prefix,
            List<string> errors)
        {
            object raw;
            if (!obj.TryGetValue(key, out raw) || raw == null)
            {
                return fallback;
            }

            if (raw is double)
            {
                return (double)raw;
            }

            errors.Add(prefix + "field '" + key + "' must be a number");
            return fallback;
        }

    }
}
