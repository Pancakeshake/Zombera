// Markdown report writer: a summary row per scenario and one table (or more) per scenario.
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.OfflineFarming.Lab
{
    internal static class ReportWriter
    {
        public static string Build(int seed, IReadOnlyList<ScenarioResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Farming balance lab");
            sb.AppendLine();
            sb.AppendLine("Hourly simulation of the shipped `FarmField`, `BodyModel`, `FoodTable` and `AutoEatRules`, linked from");
            sb.AppendLine("`Assets/01_Game/00_Framework/Core`. Fixed seed " + seed.ToString(CultureInfo.InvariantCulture) + ".");
            sb.AppendLine("Lab-only pieces: instant labour, no walking, instant cooking with the game's recipe ratios");
            sb.AppendLine("(fuel and water inputs free, leftover crops carried to the next batch), and one seed spent per plant.");
            sb.AppendLine();
            sb.Append(Kitchen.MarkdownTable());
            sb.AppendLine();
            sb.AppendLine("| Scenario | Result | Measured |");
            sb.AppendLine("|---|---|---|");
            for (var i = 0; i < results.Count; i++)
            {
                var result = results[i];
                sb.AppendLine("| " + result.Name + " | " + (result.Passed ? "**PASS**" : "**FAIL**") + " | " + result.Key + " |");
            }

            for (var i = 0; i < results.Count; i++)
            {
                var result = results[i];
                sb.AppendLine();
                sb.AppendLine("## " + result.Name);
                sb.AppendLine();
                sb.AppendLine("**" + (result.Passed ? "PASS" : "FAIL") + "** — " + result.Key);
                sb.AppendLine();
                sb.AppendLine(result.Detail);
            }

            return sb.ToString();
        }
    }
}
