// `xp`: crafts needed to reach L10/L25/L50/L100 for a realistic Starter+workbench cycle and for
// med_bandage spam, using SkillXpCost.XpToNext and C0's CraftRules + RepeatCraftFalloff.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class XpSimulation
    {
        public int Crafts;
        public float AverageAward;
        public float LastAward;
        public int LastAwardLevel;
    }

    public static class XpCommand
    {
        private static readonly int[] Targets = { 10, 25, 50, 100 };

        private const int GuardCrafts = 20000000;

        public static CommandResult Run()
        {
            var files = RecipeFiles.Load();
            var mix = BuildMix(files.Active);
            RecipeDef bandage;
            if (!files.Active.TryGet(FindBandageId(files.Active), out bandage))
            {
                WriteFailure("med_bandage recipe not found in recipes.json");
                return CommandResult.Create("xp", false, "xp FAIL missing med_bandage");
            }

            var lines = new List<string>
            {
                "# XP pacing — crafts to reach L10 / L25 / L50 / L100",
                "",
                "Formula (PLAN.md section 5): `xpPerCraft = xpBase * trivialFalloff * repeatFalloff`, "
                    + "`xpToNext = round(339 * 1.072^(level-1))`, 0 at level 100, from `SkillXpCost`.",
                "",
                "(a) realistic mix: " + mix.Count + " `Starter` recipes with outputs that need only hand/workbench-I "
                    + "and `minLevel` 0, cycled in catalog order: " + JoinIds(mix) + ".",
                "    Every completed craft uses a different recipeId, so `RepeatCraftFalloff` resets to 1.0 on every craft; "
                    + "`trivialFalloff` alone sets the late pace.",
                "(b) `med_bandage` only: schedule 1 / 0.6 / 0.3 / 0.1 then floors at 0.1 forever (never 0).",
                "",
                "| target | mix crafts | mix avg xp/craft | bandage crafts | bandage avg xp/craft |",
                "|---|---|---|---|---|"
            };

            var pass = true;
            var mixResults = new List<XpSimulation>();
            var bandageResults = new List<XpSimulation>();
            for (var i = 0; i < Targets.Length; i++)
            {
                var mixResult = Simulate(mix, Targets[i]);
                var bandageResult = Simulate(new List<RecipeDef> { bandage }, Targets[i]);
                mixResults.Add(mixResult);
                bandageResults.Add(bandageResult);
                pass = pass && mixResult.Crafts > 0 && mixResult.Crafts < GuardCrafts
                       && bandageResult.Crafts > 0 && bandageResult.Crafts < GuardCrafts;
                lines.Add("| L" + Targets[i] + " | " + mixResult.Crafts + " | "
                    + Report.Number(mixResult.AverageAward, "0.00") + " | "
                    + bandageResult.Crafts + " | "
                    + Report.Number(bandageResult.AverageAward, "0.00") + " |");
            }

            lines.Add("");
            lines.Add("Verdict (mix): " + VerdictMix(mixResults));
            lines.Add("");
            lines.Add("Verdict (bandage spam): " + VerdictBandage(bandageResults));
            lines.Add("");
            lines.Add("Repeat-falloff proof at level 1 (`med_bandage`, xpBase " + Report.Number(CraftRules.XpBaseFor(bandage), "0.00") + "):");
            lines.Add("");
            lines.Add("| consecutive craft | repeat multiplier | xp awarded |");
            lines.Add("|---|---|---|");
            var falloff = new RepeatCraftFalloff();
            for (var i = 1; i <= 7; i++)
            {
                var multiplier = falloff.NextMultiplier(bandage.Id);
                lines.Add("| " + i + " | " + Report.Number(multiplier, "0.00") + " | "
                    + Report.Number(CraftRules.XpForCraft(bandage, 1f, multiplier), "0.00") + " |");
            }

            lines.Add("");
            lines.Add("The 4th-7th crafts all award the same floor value: the schedule floors at 0.1 instead of 0, "
                + "so a long Count bill keeps training slowly. `trivialFalloff` falls to 0.1 at level 60+, which is what stops high-level farming.");
            Report.WriteText("xp.md", lines);

            var summary = "xp " + (pass ? "PASS" : "FAIL")
                + " mixL10=" + mixResults[0].Crafts + " mixL50=" + mixResults[2].Crafts
                + " mixL100=" + mixResults[3].Crafts
                + " bandageL10=" + bandageResults[0].Crafts + " bandageL50=" + bandageResults[2].Crafts
                + " bandageL100=" + bandageResults[3].Crafts;
            return CommandResult.Create("xp", pass, summary);
        }

        private static string FindBandageId(RecipeCatalog catalog)
        {
            for (var i = 0; i < catalog.All.Count; i++)
            {
                if (string.Equals(catalog.All[i].Id, "med_bandage", StringComparison.Ordinal))
                {
                    return catalog.All[i].Id;
                }
            }

            return "med_bandage";
        }

        private static List<RecipeDef> BuildMix(RecipeCatalog catalog)
        {
            var mix = new List<RecipeDef>();
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (recipe.Discovery.Kind != DiscoveryKind.Starter || recipe.IsRepair || recipe.Outputs.Count == 0)
                {
                    continue;
                }

                if (recipe.MinLevel > 0 || recipe.Station.MinTier > 1)
                {
                    continue;
                }

                if (!string.Equals(recipe.Station.TypeId, StationTypes.None, StringComparison.Ordinal) &&
                    !string.Equals(recipe.Station.TypeId, StationTypes.Workbench, StringComparison.Ordinal))
                {
                    continue;
                }

                mix.Add(recipe);
            }

            return mix;
        }

        private static XpSimulation Simulate(List<RecipeDef> cycle, int targetLevel)
        {
            var result = new XpSimulation { LastAwardLevel = 1 };
            if (cycle == null || cycle.Count == 0)
            {
                return result;
            }

            var falloff = new RepeatCraftFalloff();
            var level = 1f;
            var xp = 0f;
            var crafts = 0;
            var totalAward = 0f;
            while (level < targetLevel && crafts < GuardCrafts)
            {
                var recipe = cycle[crafts % cycle.Count];
                var multiplier = falloff.NextMultiplier(recipe.Id);
                var award = CraftRules.XpForCraft(recipe, level, multiplier);
                totalAward += award;
                xp += award;
                result.LastAward = award;
                result.LastAwardLevel = (int)level;
                crafts++;
                Advance(ref level, ref xp);
            }

            result.Crafts = crafts;
            result.AverageAward = crafts == 0 ? 0f : totalAward / crafts;
            return result;
        }

        private static void Advance(ref float level, ref float xp)
        {
            var cost = SkillXpCost.XpToNext((int)level);
            while (cost > 0 && xp >= cost && level < SkillXpCost.MaxLevel)
            {
                xp -= cost;
                level += 1f;
                cost = SkillXpCost.XpToNext((int)level);
            }
        }

        private static string VerdictMix(List<XpSimulation> results)
        {
            return results[0].Crafts + " crafts to L10, " + results[1].Crafts + " to L25, "
                + results[2].Crafts + " to L50, " + results[3].Crafts
                + " to L100; the cycle dodges repeat falloff entirely, so late progress is slow but never blocked.";
        }

        private static string VerdictBandage(List<XpSimulation> results)
        {
            return results[0].Crafts + " crafts to L10, " + results[1].Crafts + " to L25, "
                + results[2].Crafts + " to L50, " + results[3].Crafts
                + " to L100; the floor keeps the last craft worth "
                + Report.Number(results[3].LastAward, "0.000") + " xp at level " + results[3].LastAwardLevel + ".";
        }

        private static void WriteFailure(string reason)
        {
            Report.WriteText("xp.md", "# XP pacing\n\nFAIL: " + reason + "\n");
        }

        private static string JoinIds(List<RecipeDef> recipes)
        {
            var ids = new List<string>();
            for (var i = 0; i < recipes.Count; i++)
            {
                ids.Add("`" + recipes[i].Id + "`");
            }

            return string.Join(", ", ids);
        }
    }
}
