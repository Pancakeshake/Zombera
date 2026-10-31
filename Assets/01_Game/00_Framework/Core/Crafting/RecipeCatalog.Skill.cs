// Skill-key parsing/validation and the additive skillKey field in the Money Trade export.
// Split from RecipeCatalog.cs to keep both files below the 500-line limit.
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Crafting
{
    public sealed partial class RecipeCatalog
    {
        /// <summary>Absent means the legacy default; present-but-invalid is a validation error.</summary>
        private static string ReadSkillKey(Dictionary<string, object> obj, string prefix, List<string> errors)
        {
            const string fallback = CraftBoardHandler.CraftingSkillKey;
            object raw;
            if (!obj.TryGetValue("skillKey", out raw) || raw == null)
            {
                return fallback;
            }

            var text = raw as string;
            if (text == null)
            {
                errors.Add(prefix + "field 'skillKey' must be a string");
                return fallback;
            }

            if (text.Length == 0)
            {
                errors.Add(prefix + "skillKey must not be empty");
                return fallback;
            }

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var valid = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!valid)
                {
                    errors.Add(prefix + "skillKey must be lowercase ([a-z0-9_]): '" + text + "'");
                    return fallback;
                }
            }

            return text;
        }

        private static void AppendExportRecipe(StringBuilder builder, RecipeDef recipe)
        {
            builder.Append("{\"recipeId\":\"");
            builder.Append(MiniJson.Escape(recipe.Id));
            builder.Append("\",\"skillKey\":\"");
            builder.Append(MiniJson.Escape(string.IsNullOrEmpty(recipe.SkillKey)
                ? CraftBoardHandler.CraftingSkillKey
                : recipe.SkillKey));
            builder.Append("\",\"inputs\":[");
            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                var line = recipe.Inputs[i];
                var key = string.IsNullOrEmpty(line.DefId) ? line.Tag : line.DefId;
                builder.Append("[\"");
                builder.Append(MiniJson.Escape(key));
                builder.Append("\",");
                builder.Append(line.Qty.ToString(CultureInfo.InvariantCulture));
                builder.Append(']');
            }

            builder.Append("],\"outputs\":[");
            for (var i = 0; i < recipe.Outputs.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                var line = recipe.Outputs[i];
                builder.Append("[\"");
                builder.Append(MiniJson.Escape(line.DefId));
                builder.Append("\",");
                builder.Append(line.Qty.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"");
                builder.Append(recipe.QualityMode == QualityMode.Rolled ? "Rolled" : "None");
                builder.Append("\"]");
            }

            builder.Append("],\"station\":\"");
            builder.Append(MiniJson.Escape(recipe.Station.TypeId));
            builder.Append("\",\"workMinutes\":");
            builder.Append(recipe.WorkMinutes.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append('}');
        }
    }
}
