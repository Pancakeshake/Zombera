// PLAN.md §5 XP, quality score/tier and the craft gate (level, station, tools).
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class CraftRulesTests
    {
        private static RecipeDef Recipe(float workMinutes, int minLevel, float xpBase)
        {
            return new RecipeDef
            {
                Id = "r",
                WorkMinutes = workMinutes,
                MinLevel = minLevel,
                XpBase = xpBase,
                Inputs = new List<IngredientLine> { IngredientLine.FromDef("wood", 1) },
                Outputs = new List<OutputLine> { OutputLine.Create("plank", 1) }
            };
        }

        [Test]
        public void XpBaseDefaultsFromWorkMinutes()
        {
            Assert.That(CraftRules.XpBaseFor(Recipe(8f, 0, 0f)), Is.EqualTo(2.5333f).Within(1e-3f));
        }

        [Test]
        public void XpBaseDefaultsToFloorOfOne()
        {
            Assert.That(CraftRules.XpBaseFor(Recipe(-100f, 0, 0f)), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void XpBaseDefaultsToCapOfFifteen()
        {
            Assert.That(CraftRules.XpBaseFor(Recipe(300f, 0, 0f)), Is.EqualTo(15f).Within(1e-5f));
        }

        [Test]
        public void AuthoredXpBaseWins()
        {
            Assert.That(CraftRules.XpBaseFor(Recipe(8f, 0, 7.5f)), Is.EqualTo(7.5f).Within(1e-5f));
        }

        [Test]
        public void TrivialFalloffAtRecipeLevelIsCappedToOne()
        {
            Assert.That(CraftRules.TrivialFalloff(10f, 10), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void TrivialFalloffUntilTwentyLevelsAboveIsOne()
        {
            Assert.That(CraftRules.TrivialFalloff(30f, 10), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void TrivialFalloffAtFortyAboveIsHalf()
        {
            Assert.That(CraftRules.TrivialFalloff(50f, 10), Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void TrivialFalloffAtSixtyAboveIsFloor()
        {
            Assert.That(CraftRules.TrivialFalloff(70f, 10), Is.EqualTo(0.1f).Within(1e-5f));
        }

        [Test]
        public void TrivialFalloffFarAboveStaysAtFloor()
        {
            Assert.That(CraftRules.TrivialFalloff(100f, 0), Is.EqualTo(0.1f).Within(1e-5f));
        }

        [Test]
        public void XpForCraftMultipliesBaseTrivialAndRepeat()
        {
            var recipe = Recipe(0f, 0, 10f);
            Assert.That(CraftRules.XpForCraft(recipe, 20f, 0.6f), Is.EqualTo(6f).Within(1e-5f));
        }

        [Test]
        public void QualityScoreBaseline()
        {
            Assert.That(CraftRules.QualityScore(1f, 1f, 1, 0, 0, 0f), Is.EqualTo(0.05f).Within(1e-5f));
        }

        [Test]
        public void QualityScoreMaximumTerms()
        {
            Assert.That(CraftRules.QualityScore(100f, 4f, 3, 2, 0, 0.12f), Is.EqualTo(1.12f).Within(1e-5f));
        }

        [Test]
        public void QualityScoreDifficultyPenalty()
        {
            Assert.That(CraftRules.QualityScore(100f, 4f, 3, 2, 100, 0.12f), Is.EqualTo(0.87f).Within(1e-5f));
        }

        [Test]
        public void QualityScoreClampsNoiseToUniformRange()
        {
            var wild = CraftRules.QualityScore(100f, 4f, 3, 2, 0, 5f);
            var edge = CraftRules.QualityScore(100f, 4f, 3, 2, 0, 0.12f);
            Assert.That(wild, Is.EqualTo(edge).Within(1e-5f));
        }

        [TestCase(0.19f, 1f, 0)]
        [TestCase(0.20f, 1f, 1)]
        [TestCase(0.44f, 1f, 1)]
        [TestCase(0.45f, 1f, 2)]
        [TestCase(0.69f, 1f, 2)]
        [TestCase(0.70f, 1f, 3)]
        [TestCase(0.87f, 1f, 3)]
        [TestCase(0.88f, 50f, 4)]
        [TestCase(0.88f, 49f, 3)]
        [TestCase(1.00f, 49f, 3)]
        public void TierForScoreThresholds(float score, float level, int expected)
        {
            Assert.That(CraftRules.TierForScore(score, level), Is.EqualTo(expected));
        }

        [Test]
        public void QualityModeNoneWritesCommonAndDoesNotRoll()
        {
            var random = new ScriptedRandomSource(0.9999f);
            var tier = CraftRules.RollQuality(QualityMode.None, 100f, 4f, 3, 2, 0, random);
            Assert.That(tier, Is.EqualTo(1));
            Assert.That(random.DrawCount, Is.EqualTo(0));
        }

        [Test]
        public void RollQualityPerfectAtLevelHundredIsMasterwork()
        {
            var tier = CraftRules.RollQuality(QualityMode.Rolled, 100f, 4f, 3, 2, 0, new FixedRandomSource(0.5f));
            Assert.That(tier, Is.EqualTo(4));
        }

        [Test]
        public void RollQualityMasterworkIsGatedBelowLevelFifty()
        {
            var tier = CraftRules.RollQuality(QualityMode.Rolled, 49f, 4f, 3, 2, 0, new FixedRandomSource(0.9999f));
            Assert.That(tier, Is.EqualTo(3));
        }

        [Test]
        public void RecipeOverloadUsesRecipeQualityModeAndMinLevel()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.QualityMode = QualityMode.Rolled;
            var tier = CraftRules.RollQuality(recipe, 100f, 4f, 3, 2, new FixedRandomSource(0.5f));
            Assert.That(tier, Is.EqualTo(4));

            recipe.MinLevel = 100;
            var penalised = CraftRules.RollQuality(recipe, 100f, 4f, 3, 2, new FixedRandomSource(0.5f));
            Assert.That(penalised, Is.EqualTo(3));
        }

        [Test]
        public void CanCraftRejectsNullRecipe()
        {
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(null, 10f, StationContext.Hand, null, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.UnknownRecipe));
        }

        [Test]
        public void CanCraftRejectsLowLevel()
        {
            var recipe = Recipe(10f, 10, 0f);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 9f, StationContext.Hand, null, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.LevelTooLow));
        }

        [Test]
        public void HandRecipeNeedsNoStation()
        {
            var recipe = Recipe(10f, 0, 0f);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.Missing, null, out reason);
            Assert.That(ok, Is.True);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.None));
        }

        [Test]
        public void StationRecipeRequiresARegisteredStation()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Station = StationReq.At(StationTypes.Workbench, 1);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.Missing, null, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.StationRequired));
        }

        [Test]
        public void WrongStationTypeIsRejected()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Station = StationReq.At(StationTypes.Workbench, 1);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.At(StationTypes.Forge, 3), null, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.WrongStation));
        }

        [Test]
        public void StationTierGateIsRejected()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Station = StationReq.At(StationTypes.Workbench, 2);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.At(StationTypes.Workbench, 1), null, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.StationTierTooLow));
        }

        [Test]
        public void StationAndToolSuccess()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Station = StationReq.At(StationTypes.Workbench, 2);
            recipe.Tools = new List<ToolLine> { ToolLine.Create("tool_hammer", 1) };
            var tools = new FakeTools();
            tools.Set("tool_hammer", 1);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.At(StationTypes.Workbench, 2), tools, out reason);
            Assert.That(ok, Is.True);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.None));
        }

        [Test]
        public void MissingToolIsRejected()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Tools = new List<ToolLine> { ToolLine.Create("tool_hammer", 0) };
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.Hand, new FakeTools(), out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.MissingTool));
        }

        [Test]
        public void ToolTierGateIsRejected()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Tools = new List<ToolLine> { ToolLine.Create("tool_hammer", 2) };
            var tools = new FakeTools();
            tools.Set("tool_hammer", 1);
            CraftBlockReason reason;
            var ok = CraftRules.CanCraft(recipe, 1f, StationContext.Hand, tools, out reason);
            Assert.That(ok, Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.ToolTierTooLow));
        }

        [Test]
        public void ImprovisedTierZeroToolQualifies()
        {
            var recipe = Recipe(10f, 0, 0f);
            recipe.Tools = new List<ToolLine> { ToolLine.Create("tool_hammer", 0) };
            var tools = new FakeTools();
            tools.Set("tool_hammer", 0);
            CraftBlockReason reason;
            Assert.That(CraftRules.CanCraft(recipe, 1f, StationContext.Hand, tools, out reason), Is.True);
        }

        private sealed class FakeTools : IToolProvider
        {
            private readonly Dictionary<string, int> _tiers = new Dictionary<string, int>();

            public void Set(string tag, int tier)
            {
                _tiers[tag] = tier;
            }

            public int HighestToolTier(string tag)
            {
                int tier;
                return _tiers.TryGetValue(tag, out tier) ? tier : -1;
            }
        }
    }
}
