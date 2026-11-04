// Crafting catalogue probe: sell(output)/buy(inputs) at skill 50, collapse 0, trader, for all 30 recipes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Zombera.Economy;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class CraftProbe
    {
        public const double BandMin = 1.10;
        public const double BandMax = 2.50;

        public static void Run(SimulationResult result)
        {
            string recipesPath = Path.Combine(
                LabPaths.CraftingWorktree, "artifacts", "crafting", "lab", "recipes-export.json");
            string tagsPath = Path.Combine(
                LabPaths.CraftingWorktree, "tools", "offline-crafting", "data", "item-tags.proposed.json");
            if (!File.Exists(recipesPath) || !File.Exists(tagsPath))
            {
                result.CraftMarginNote = "pending Crafting's catalog (recipes-export.json/item-tags.proposed.json)";
                return;
            }

            var values = ItemValueTable.Parse(File.ReadAllText(LabPaths.ItemValuesPath));
            var prices = new PriceModel(values);
            var tags = LoadTags(tagsPath);
            SocialJsonValue root = SocialJson.Parse(File.ReadAllText(recipesPath));
            SocialJsonValue recipes = root.Get("recipes");
            if (recipes == null || recipes.Kind != SocialJsonKind.Array)
            {
                result.CraftMarginNote = "pending Crafting's catalog (no recipes array)";
                return;
            }

            var context = TraderContext.Trader(0.0);
            var skills = PlayerTradeSkills.Level(50);
            int missing = 0;
            for (int r = 0; r < recipes.Count; r++)
            {
                SocialJsonValue recipe = recipes[r];
                var row = new CraftMarginRow
                {
                    RecipeId = recipe.GetString("recipeId", "recipe-" + r),
                    Station = recipe.GetString("station", "none")
                };
                row.Buy = InputCost(recipe.Get("inputs"), tags, values, prices, context, skills, ref missing);
                row.Sell = OutputValue(recipe.Get("outputs"), values, prices, context, skills, ref missing);
                row.InputLines = LineCount(recipe.Get("inputs"));
                row.OutputLines = LineCount(recipe.Get("outputs"));
                row.Ratio = row.Buy > 0.0 ? row.Sell / row.Buy : 0.0;
                row.Flag = Flag(row);
                result.CraftMargins.Add(row);
            }

            result.CraftMargins.Sort(CompareMargins);
            for (int i = 0; i < result.CraftMargins.Count; i++)
            {
                CraftMarginRow row = result.CraftMargins[i];
                if (row.Ratio > BandMax)
                {
                    result.CraftPrinters.Add(row.RecipeId + " " + row.Ratio.ToString("0.##")
                        + "x (sell " + row.Sell.ToString("0.##") + " / buy " + row.Buy.ToString("0.##") + ")");
                }
                else if (row.Ratio > 0.0 && row.Ratio < BandMin)
                {
                    result.CraftBelowBand.Add(row.RecipeId + " " + row.Ratio.ToString("0.##")
                        + "x (sell " + row.Sell.ToString("0.##") + " / buy " + row.Buy.ToString("0.##") + ")");
                }
            }

            int above = CountFlag(result, "above band");
            int below = CountFlag(result, "below band");
            result.CraftMarginNote = result.CraftMargins.Count + " recipes priced at skill 50 / collapse 0 / trader; "
                + above + " above " + BandMax + "x, " + below + " below " + BandMin
                + "x, " + missing + " unresolved input tokens";
        }

        public static string BuildMarkdown(SimulationResult sim)
        {
            var lines = new List<string>();
            lines.Add("# E1 craft margins (all 30 recipes, skill 50, collapse 0, trader)");
            lines.Add(string.Empty);
            lines.Add("margin = sum(sell(outputs at Normal)) / sum(buy(inputs)); inputs resolved through");
            lines.Add("item-tags.proposed.json to the cheapest priced def carrying the tag. Flags: outside the");
            lines.Add(BandMin + "-" + BandMax + " band (E1c target).");
            lines.Add(string.Empty);
            lines.Add("| # | recipe | station | buy | sell | margin | flag |");
            lines.Add("|---:|---|---|---:|---:|---:|---|");
            for (int i = 0; i < sim.CraftMargins.Count; i++)
            {
                CraftMarginRow row = sim.CraftMargins[i];
                lines.Add("| " + (i + 1) + " | " + row.RecipeId + " | " + row.Station + " | "
                    + row.Buy.ToString("0.##") + " | " + row.Sell.ToString("0.##") + " | "
                    + row.Ratio.ToString("0.###") + " | " + row.Flag + " |");
            }

            return string.Join("\n", lines) + "\n";
        }

        private static Dictionary<string, List<string>> LoadTags(string tagsPath)
        {
            var tags = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            SocialJsonValue root = SocialJson.Parse(File.ReadAllText(tagsPath));
            SocialJsonValue items = root.Get("items");
            if (items == null || items.Kind != SocialJsonKind.Array)
            {
                return tags;
            }

            for (int i = 0; i < items.Count; i++)
            {
                SocialJsonValue item = items[i];
                string defId = item.GetString("defId", null);
                SocialJsonValue itemTags = item.Get("tags");
                if (string.IsNullOrEmpty(defId) || itemTags == null || itemTags.Kind != SocialJsonKind.Array)
                {
                    continue;
                }

                for (int t = 0; t < itemTags.Count; t++)
                {
                    string tag = itemTags[t].AsString(null);
                    if (string.IsNullOrEmpty(tag))
                    {
                        continue;
                    }

                    if (!tags.TryGetValue(tag, out List<string> list))
                    {
                        list = new List<string>();
                        tags[tag] = list;
                    }

                    list.Add(defId);
                }
            }

            return tags;
        }

        private static double InputCost(
            SocialJsonValue inputs,
            Dictionary<string, List<string>> tags,
            ItemValueTable values,
            PriceModel prices,
            TraderContext context,
            PlayerTradeSkills skills,
            ref int missing)
        {
            double total = 0.0;
            if (inputs == null || inputs.Kind != SocialJsonKind.Array)
            {
                return total;
            }

            for (int i = 0; i < inputs.Count; i++)
            {
                SocialJsonValue line = inputs[i];
                string token = line[0].AsString(null);
                int quantity = line.Count > 1 ? line[1].AsInt(0) : 0;
                string defId = ResolveDef(token, tags, values, prices, context, skills);
                if (string.IsNullOrEmpty(defId) || !values.Contains(defId))
                {
                    missing++;
                    continue;
                }

                total += quantity * prices.BuyPriceDollars(defId, 1, context, skills);
            }

            return total;
        }

        private static double OutputValue(
            SocialJsonValue outputs,
            ItemValueTable values,
            PriceModel prices,
            TraderContext context,
            PlayerTradeSkills skills,
            ref int missing)
        {
            double total = 0.0;
            if (outputs == null || outputs.Kind != SocialJsonKind.Array)
            {
                return total;
            }

            for (int i = 0; i < outputs.Count; i++)
            {
                SocialJsonValue line = outputs[i];
                string defId = line[0].AsString(null);
                int quantity = line.Count > 1 ? line[1].AsInt(0) : 0;
                if (string.IsNullOrEmpty(defId) || !values.Contains(defId))
                {
                    missing++;
                    continue;
                }

                total += quantity * prices.SellPriceDollars(defId, 1, context, skills, 0, false);
            }

            return total;
        }

        private static string ResolveDef(
            string token,
            Dictionary<string, List<string>> tags,
            ItemValueTable values,
            PriceModel prices,
            TraderContext context,
            PlayerTradeSkills skills)
        {
            if (string.IsNullOrEmpty(token))
            {
                return null;
            }

            if (values.Contains(token))
            {
                return token;
            }

            if (!tags.TryGetValue(token, out List<string> candidates))
            {
                return null;
            }

            string best = null;
            int bestPrice = int.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!values.Contains(candidates[i]))
                {
                    continue;
                }

                int price = prices.BuyPriceDollars(candidates[i], 1, context, skills);
                if (best == null || price < bestPrice
                    || (price == bestPrice && string.CompareOrdinal(candidates[i], best) < 0))
                {
                    best = candidates[i];
                    bestPrice = price;
                }
            }

            return best;
        }

        private static int LineCount(SocialJsonValue lines)
        {
            return lines != null && lines.Kind == SocialJsonKind.Array ? lines.Count : 0;
        }

        private static string Flag(CraftMarginRow row)
        {
            if (row.InputLines == 0 || row.OutputLines == 0)
            {
                return "no sale output";
            }

            if (row.Ratio > BandMax)
            {
                return "above band";
            }

            return row.Ratio < BandMin ? "below band" : string.Empty;
        }

        private static int CountFlag(SimulationResult sim, string flag)
        {
            int count = 0;
            for (int i = 0; i < sim.CraftMargins.Count; i++)
            {
                if (string.Equals(sim.CraftMargins[i].Flag, flag, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        private static int CompareMargins(CraftMarginRow left, CraftMarginRow right)
        {
            int byRatio = right.Ratio.CompareTo(left.Ratio);
            return byRatio != 0 ? byRatio : string.CompareOrdinal(left.RecipeId, right.RecipeId);
        }
    }
}
