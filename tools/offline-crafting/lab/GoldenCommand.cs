// `golden`: the economy-loop invariant. For every recipe, the maximum salvage yield of its output
// (condition 1, level 100, max roll) must not exceed what the recipe consumes, with tag inputs
// counted through item-tags.proposed.json. Includes a 2-step loop scan and an EXPECT-FAIL control.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class GoldenRecipeDetail
    {
        public string Id = "";
        public bool Pass = true;
        public string Detail = "";
    }

    public sealed class GoldenReport
    {
        public List<GoldenRecipeDetail> Recipes = new List<GoldenRecipeDetail>();
        public int FailureCount;
        public int PairCount;
        public bool PairPass = true;
        public List<string> PairFailures = new List<string>();
        public bool ControlCaught;
        public string ControlDetail = "";

        public bool Pass
        {
            get { return FailureCount == 0 && PairPass && ControlCaught; }
        }
    }

    public static class GoldenCommand
    {
        private const float MaxLevel = 100f;
        private const float FullCondition = 1f;

        public static CommandResult Run()
        {
            var recipes = RecipeFiles.Load();
            var tags = ItemTagCatalog.Load(LabPaths.ItemTagsJson);
            var salvage = SalvageCatalog.Load(LabPaths.SalvageJson);

            var report = CheckCatalog(recipes.Active, tags, salvage.FreshTable(), true);
            RunControl(report, recipes.Active, tags, salvage);
            WriteReport(report, recipes.Active.Count);

            var summary = "golden " + (report.Pass ? "PASS" : "FAIL")
                + " recipes=" + recipes.Active.Count
                + " pass=" + (recipes.Active.Count - report.FailureCount)
                + " fail=" + report.FailureCount
                + " pairs=" + report.PairCount
                + " control=" + (report.ControlCaught ? "CAUGHT" : "NOT-CAUGHT");
            return CommandResult.Create("golden", report.Pass, summary);
        }

        private static GoldenReport CheckCatalog(
            RecipeCatalog catalog,
            ItemTagCatalog tags,
            SalvageTable table,
            bool scanPairs)
        {
            var report = new GoldenReport();
            var salvaged = new List<RecipeDef>();
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                var detail = CheckRecipe(recipe, tags, table);
                report.Recipes.Add(detail);
                if (!detail.Pass)
                {
                    report.FailureCount++;
                }

                if (recipe.Outputs.Count > 0)
                {
                    salvaged.Add(recipe);
                }
            }

            if (scanPairs)
            {
                ScanTwoStepLoops(report, salvaged, tags, table);
            }

            return report;
        }

        private static GoldenRecipeDetail CheckRecipe(RecipeDef recipe, ItemTagCatalog tags, SalvageTable table)
        {
            var detail = new GoldenRecipeDetail { Id = recipe.Id, Pass = true, Detail = "" };
            if (recipe.Outputs.Count == 0)
            {
                detail.Detail = "repair row, no output to salvage (nothing can loop)";
                return detail;
            }

            var consumed = Consumption(recipe, tags);
            var missing = new List<string>();
            var yields = SalvageMax(recipe, tags, table, missing);
            if (missing.Count > 0)
            {
                detail.Pass = false;
                detail.Detail = "no salvage path: " + string.Join("; ", missing);
                return detail;
            }

            var parts = new List<string>();
            var failed = false;
            foreach (var pair in yields)
            {
                var allowed = Value(consumed, pair.Key);
                var pass = pair.Value <= allowed;
                parts.Add(FormatMaterial(pair.Key) + " " + pair.Value + " <= " + allowed);
                if (!pass)
                {
                    failed = true;
                }
            }

            detail.Pass = !failed;
            detail.Detail = parts.Count == 0 ? "salvage path yields nothing" : string.Join("; ", parts);
            return detail;
        }

        /// <summary>Max yield: condition 1, level 100 and every line's Max roll, times output qty.</summary>
        private static Dictionary<string, int> SalvageMax(
            RecipeDef recipe,
            ItemTagCatalog tags,
            SalvageTable table,
            List<string> missing)
        {
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            var scale = SalvageRules.YieldScale(MaxLevel) * FullCondition;
            for (var o = 0; o < recipe.Outputs.Count; o++)
            {
                var output = recipe.Outputs[o];
                SalvageSourceKind kind;
                List<SalvageLine> lines;
                if (!table.TryResolve(output.DefId, tags.TagsOf(output.DefId), null, out kind, out lines) || lines == null)
                {
                    missing.Add(output.DefId + " (defId or tag)");
                    continue;
                }

                for (var i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    var qty = (int)Math.Round(line.Max * scale, MidpointRounding.AwayFromZero) * output.Qty;
                    Add(totals, line.OutputDefId, qty);
                }
            }

            return totals;
        }

        private static Dictionary<string, int> Consumption(RecipeDef recipe, ItemTagCatalog tags)
        {
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                if (!line.UsesTag)
                {
                    Add(totals, line.DefId, line.Qty);
                    continue;
                }

                for (var item = 0; item < tags.Items.Count; item++)
                {
                    var candidate = tags.Items[item];
                    if (tags.HasTag(candidate.DefId, line.Tag))
                    {
                        Add(totals, candidate.DefId, line.Qty);
                    }
                }
            }

            return totals;
        }

        private static void ScanTwoStepLoops(
            GoldenReport report,
            List<RecipeDef> recipes,
            ItemTagCatalog tags,
            SalvageTable table)
        {
            for (var a = 0; a < recipes.Count; a++)
            {
                var first = recipes[a];
                for (var b = 0; b < recipes.Count; b++)
                {
                    var second = recipes[b];
                    report.PairCount++;
                    var yields = AddMaps(
                        SalvageMax(first, tags, table, new List<string>()),
                        SalvageMax(second, tags, table, new List<string>()));
                    var consumed = AddMaps(Consumption(first, tags), Consumption(second, tags));
                    foreach (var pair in yields)
                    {
                        if (pair.Value > Value(consumed, pair.Key))
                        {
                            report.PairPass = false;
                            report.PairFailures.Add(first.Id + " + " + second.Id + ": " + FormatMaterial(pair.Key)
                                + " salvage " + pair.Value + " > consumed " + Value(consumed, pair.Key));
                        }
                    }
                }
            }
        }

        private static void RunControl(
            GoldenReport report,
            RecipeCatalog catalog,
            ItemTagCatalog tags,
            SalvageCatalog salvage)
        {
            var doctored = salvage.FreshTable();
            doctored.AddDef("weapon_spiked_bat", SalvageLine.Create("mat_wood", 99, 99));
            var control = CheckCatalog(catalog, tags, doctored, false);
            var caught = false;
            for (var i = 0; i < control.Recipes.Count; i++)
            {
                if (string.Equals(control.Recipes[i].Id, "weapon_spiked_bat", StringComparison.Ordinal) && !control.Recipes[i].Pass)
                {
                    caught = true;
                }
            }

            report.ControlCaught = caught && control.FailureCount > 0;
            report.ControlDetail = "doctored salvage weapon_spiked_bat -> mat_wood max 99; golden reported "
                + control.FailureCount + " failure(s), expected weapon_spiked_bat FAIL: "
                + (report.ControlCaught ? "CAUGHT" : "NOT CAUGHT");
        }

        private static Dictionary<string, int> AddMaps(Dictionary<string, int> left, Dictionary<string, int> right)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in left)
            {
                Add(result, pair.Key, pair.Value);
            }

            foreach (var pair in right)
            {
                Add(result, pair.Key, pair.Value);
            }

            return result;
        }

        private static void Add(Dictionary<string, int> map, string key, int qty)
        {
            int current;
            map.TryGetValue(key, out current);
            map[key] = current + qty;
        }

        private static int Value(Dictionary<string, int> map, string key)
        {
            int value;
            return map.TryGetValue(key, out value) ? value : 0;
        }

        private static string FormatMaterial(string defId)
        {
            return defId.StartsWith("mat_", StringComparison.Ordinal) ? defId.Substring(4) : defId;
        }

        private static void WriteReport(GoldenReport report, int recipeCount)
        {
            var lines = new List<string>
            {
                "Zombera crafting economy golden check",
                "policy: max salvage yield (condition 1.0, level 100, max roll, all outputs) <= recipe material consumption",
                "tag inputs are counted per material through item-tags.proposed.json (worst case: a tag line could be all of that material)",
                "recipe: " + recipeCount + " shipped, " + report.Recipes.Count + " checked",
                ""
            };

            for (var i = 0; i < report.Recipes.Count; i++)
            {
                var recipe = report.Recipes[i];
                lines.Add((recipe.Pass ? "PASS " : "FAIL ") + recipe.Id + ": " + recipe.Detail);
            }

            lines.Add("");
            lines.Add("2-step loop scan (craft A -> salvage -> craft B -> salvage): "
                + (report.PairPass ? "PASS" : "FAIL") + " pairs=" + report.PairCount);
            for (var i = 0; i < report.PairFailures.Count; i++)
            {
                lines.Add("  - " + report.PairFailures[i]);
            }

            lines.Add("");
            lines.Add("EXPECT-FAIL control: " + (report.ControlCaught ? "PASS" : "FAIL")
                + " - " + report.ControlDetail);
            lines.Add("");
            lines.Add("RESULT: " + (report.Pass ? "PASS" : "FAIL")
                + " (recipes=" + report.Recipes.Count + ", failures=" + report.FailureCount
                + ", pairs=" + report.PairCount + ", control=" + (report.ControlCaught ? "caught" : "not caught") + ")");
            Report.WriteText("golden.txt", lines);
        }
    }
}
