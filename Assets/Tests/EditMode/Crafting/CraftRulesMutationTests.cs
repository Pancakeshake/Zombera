using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class CraftRulesMutationTests
    {
        [Test]
        public void HandAndMissingDescribeDistinctStationContexts()
        {
            var hand = StationContext.Hand;
            Assert.That(hand.TypeId, Is.EqualTo(StationTypes.None));
            Assert.That(hand.Tier, Is.EqualTo(1));
            Assert.That(hand.Present, Is.True);

            var missing = StationContext.Missing;
            Assert.That(missing.TypeId, Is.EqualTo(string.Empty));
            Assert.That(missing.Tier, Is.Zero);
            Assert.That(missing.Present, Is.False);
        }

        [Test]
        public void AbsentToolListAllowsCraftingWithoutAToolProvider()
        {
            var recipe = new RecipeDef { Tools = null };
            Assert.That(CraftRules.CanCraft(recipe, recipe.MinLevel, StationContext.Hand, null, out var reason), Is.True);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.None));
        }

        [Test]
        public void AbsentToolProviderCannotSupplyEvenAnImprovisedTool()
        {
            var recipe = new RecipeDef();
            recipe.Tools.Add(ToolLine.Create("tool_hammer", 0));
            Assert.That(CraftRules.CanCraft(recipe, recipe.MinLevel, StationContext.Hand, null, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.MissingTool));
        }

        [Test]
        public void MissingRecipeHasFallbackBaseButGrantsNoXp()
        {
            Assert.That(CraftRules.XpBaseFor(null), Is.EqualTo(1f));
            Assert.That(CraftRules.XpForCraft(null, 10f, 1f), Is.Zero);
        }

        [Test]
        public void NegativeRepeatMultiplierCannotDeductXp()
        {
            var recipe = new RecipeDef { XpBase = 8f };
            Assert.That(CraftRules.XpForCraft(recipe, 1f, -0.5f), Is.Zero);
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void InvalidXpPacingUsesTheUnscaledAward(float pacing)
        {
            var recipe = new RecipeDef { XpBase = 8f, XpPacing = pacing };
            Assert.That(CraftRules.XpForCraft(recipe, 1f, 0.5f), Is.EqualTo(4f));
        }

        [Test]
        public void AbsentQualityRandomUsesMidpointAtTierBoundary()
        {
            // Input tier four contributes 0.20, exactly the threshold for common quality.
            Assert.That(CraftRules.RollQuality(QualityMode.Rolled, 1f, 4f, 1, 0, 0, null), Is.EqualTo(1));
        }

        [Test]
        public void MissingRecipeProducesCommonQualityWithoutADraw()
        {
            var random = new FixedRandomSource(0f);
            Assert.That(CraftRules.RollQuality(null, 100f, 4f, 3, 2, random), Is.EqualTo(1));
            Assert.That(random.DrawCount, Is.Zero);
        }

        [Test]
        public void IntegerClampEnforcesBothBounds()
        {
            Assert.That(CraftRules.Clamp(-2, 1, 3), Is.EqualTo(1));
            Assert.That(CraftRules.Clamp(4, 1, 3), Is.EqualTo(3));
        }

        private static SalvageTable Table(int min, int max)
        {
            var table = new SalvageTable();
            table.AddDef("crate", SalvageLine.Create("wood", min, max));
            return table;
        }

        [Test]
        public void MissingTableOrUnavailableOutputSpaceReturnsNoSalvage()
        {
            var table = Table(1, 1);
            var buffer = new[] { new SalvageYield { DefId = "existing", Qty = 7 } };
            var random = new FixedRandomSource(0.5f);
            AssertNoSalvage(SalvageRules.Roll(null, "crate", null, null, 1f, 100f, random, null, buffer));
            AssertNoSalvage(SalvageRules.Roll(table, "crate", null, null, 1f, 100f, random, null, null));
            AssertNoSalvage(SalvageRules.Roll(table, "crate", null, null, 1f, 100f, random, null, new SalvageYield[0]));
            Assert.That(buffer[0].Qty, Is.EqualTo(7));
            Assert.That(random.DrawCount, Is.Zero);
        }

        private static void AssertNoSalvage(SalvageResult result)
        {
            Assert.That(result.Found, Is.False);
            Assert.That(result.LineCount, Is.Zero);
            Assert.That(result.TotalQuantity, Is.Zero);
        }

        [TestCase(2, 6, 0.5f, 4)]
        [TestCase(6, 2, 0.99f, 6)]
        [TestCase(-4, 4, 0.5f, 2)]
        public void SalvageRollUsesInclusiveNormalizedBounds(int min, int max, float draw, int expected)
        {
            var buffer = new SalvageYield[1];
            var result = SalvageRules.Roll(Table(min, max), "crate", null, null, 1f, 100f,
                new FixedRandomSource(draw), null, buffer);
            Assert.That(result.TotalQuantity, Is.EqualTo(expected));
            Assert.That(buffer[0].Qty, Is.EqualTo(expected));
        }

        [Test]
        public void NonpositiveRangePreservesTheDrawForTheNextSalvageLine()
        {
            var table = new SalvageTable();
            table.AddDef("crate", SalvageLine.Create("paint", -1, 0), SalvageLine.Create("wood", 1, 3));
            var buffer = new SalvageYield[2];
            var random = new ScriptedRandomSource(0.9f, 0f);
            var result = SalvageRules.Roll(table, "crate", null, null, 1f, 100f, random, null, buffer);
            Assert.That(buffer[0].Qty, Is.Zero);
            Assert.That(buffer[1].Qty, Is.EqualTo(3));
            Assert.That(result.TotalQuantity, Is.EqualTo(3));
            Assert.That(random.DrawCount, Is.EqualTo(1));
        }

        [Test]
        public void FullWidthSalvageRangeNeverEmitsANegativeQuantity()
        {
            var buffer = new SalvageYield[1];
            var result = SalvageRules.Roll(Table(0, int.MaxValue), "crate", null, null, 1f, 100f,
                new FixedRandomSource(0.5f), null, buffer);
            Assert.That(buffer[0].Qty, Is.GreaterThanOrEqualTo(0));
            Assert.That(result.TotalQuantity, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void SalvageWithoutARandomSourceUsesLowerBound()
        {
            var buffer = new SalvageYield[1];
            var result = SalvageRules.Roll(Table(2, 6), "crate", null, null, 1f, 100f, null, null, buffer);
            Assert.That(result.TotalQuantity, Is.EqualTo(2));
            Assert.That(buffer[0].Qty, Is.EqualTo(2));
        }
    }
}
