// Tiny JSON catalog builders shared by the catalog/handler tests (no fixtures on disk).
using System.Text;

namespace Zombera.Tests.EditMode.Crafting
{
    internal static class CatalogTestData
    {
        public static string Catalog(params string[] recipes)
        {
            var builder = new StringBuilder();
            builder.Append("{\"version\":1,\"recipes\":[");
            var count = recipes == null ? 0 : recipes.Length;
            for (var i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(recipes[i]);
            }

            builder.Append("]}");
            return builder.ToString();
        }

        public static string Recipe(
            string id = "recipe_bandage",
            string displayName = "Bandage",
            string category = "Medical",
            string inputs = "[{\"tag\":\"cloth\",\"qty\":2}]",
            string tools = "[]",
            string stationType = "none",
            int stationTier = 1,
            string workMinutes = "8",
            string minLevel = "0",
            string outputs = "[{\"defId\":\"med_bandage\",\"qty\":1}]",
            string qualityMode = "Rolled",
            string discovery = "Starter",
            string skillKey = null,
            string extra = "")
        {
            var builder = new StringBuilder();
            builder.Append("{\"id\":\"").Append(id).Append('"');
            builder.Append(",\"displayName\":\"").Append(displayName).Append('"');
            builder.Append(",\"category\":\"").Append(category).Append('"');
            if (skillKey != null)
            {
                builder.Append(",\"skillKey\":\"").Append(skillKey).Append('"');
            }

            builder.Append(",\"inputs\":").Append(inputs);
            builder.Append(",\"tools\":").Append(tools);
            builder.Append(",\"station\":{\"typeId\":\"").Append(stationType);
            builder.Append("\",\"minTier\":").Append(stationTier).Append('}');
            builder.Append(",\"workMinutes\":").Append(workMinutes);
            builder.Append(",\"minLevel\":").Append(minLevel);
            builder.Append(",\"outputs\":").Append(outputs);
            builder.Append(",\"qualityMode\":\"").Append(qualityMode).Append('"');
            builder.Append(",\"discovery\":\"").Append(discovery).Append('"');
            builder.Append(extra);
            builder.Append('}');
            return builder.ToString();
        }
    }
}
