// PLAN.md §11: key precedence, yield formula, recipe cap, 50% XP and prop-salvage tuning.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class SalvageTests
    {
        private static SalvageTable Table()
        {
            var table = new SalvageTable();
            table.AddDef("weapon_machete", SalvageLine.Create("scrap", 3, 3));
            table.AddTag("scrap", SalvageLine.Create("scrap_from_tag", 2, 2));
            table.AddRole("Seating", SalvageLine.Create("wood", 4, 4));
            return table;
        }

        [Test]
        public void DefIdWinsOverTagAndRole()
        {
            SalvageSourceKind kind;
            List<SalvageLine> lines;
            var found = Table().TryResolve("weapon_machete", new[] { "scrap" }, "Seating", out kind, out lines);
            Assert.That(found, Is.True);
            Assert.That(kind, Is.EqualTo(SalvageSourceKind.DefId));
            Assert.That(lines[0].OutputDefId, Is.EqualTo("scrap"));
        }

        [Test]
        public void TagIsUsedWhenNoDefEntryExists()
        {
            SalvageSourceKind kind;
            List<SalvageLine> lines;
            var found = Table().TryResolve("unknown_item", new[] { "scrap" }, "Seating", out kind, out lines);
            Assert.That(found, Is.True);
            Assert.That(kind, Is.EqualTo(SalvageSourceKind.Tag));
            Assert.That(lines[0].OutputDefId, Is.EqualTo("scrap_from_tag"));
        }

        [Test]
        public void RoleIsUsedWhenNoDefOrTagEntryExists()
        {
            SalvageSourceKind kind;
            List<SalvageLine> lines;
            var found = Table().TryResolve("unknown_item", new[] { "cloth" }, "Seating", out kind, out lines);
            Assert.That(found, Is.True);
            Assert.That(kind, Is.EqualTo(SalvageSourceKind.Role));
            Assert.That(lines[0].OutputDefId, Is.EqualTo("wood"));
        }

        [Test]
        public void NoEntryReportsNotFound()
        {
            var result = SalvageRules.Roll(
                Table(), "unknown", new[] { "cloth" }, "Table", 1f, 1f,
                new FixedRandomSource(0f), null, new SalvageYield[4]);
            Assert.That(result.Found, Is.False);
            Assert.That(result.LineCount, Is.EqualTo(0));
        }

        [Test]
        public void YieldAtLowLevelAppliesSixtyPercentScale()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 1f, 1f,
                new FixedRandomSource(0f), null, new SalvageYield[2]);
            Assert.That(result.Found, Is.True);
            Assert.That(result.LineCount, Is.EqualTo(1));
            Assert.That(result.TotalQuantity, Is.EqualTo(2));
        }

        [Test]
        public void ConditionScalesTheYield()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 0.5f, 1f,
                new FixedRandomSource(0f), null, new SalvageYield[2]);
            Assert.That(result.TotalQuantity, Is.EqualTo(1));
        }

        [Test]
        public void LevelHundredScalesByOne()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 1f, 100f,
                new FixedRandomSource(0f), null, new SalvageYield[2]);
            Assert.That(result.TotalQuantity, Is.EqualTo(3));
        }

        [Test]
        public void YieldIsClampedToRecipeInputRequirement()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 1f, 100f,
                new FixedRandomSource(0f), defId => 1, new SalvageYield[2]);
            Assert.That(result.TotalQuantity, Is.EqualTo(1));
        }

        [Test]
        public void NullCapLeavesTheYieldUnclamped()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 1f, 100f,
                new FixedRandomSource(0f), null, new SalvageYield[2]);
            Assert.That(result.TotalQuantity, Is.EqualTo(3));
        }

        [Test]
        public void ZeroCapIsTreatedAsNoKnownRequirement()
        {
            var result = SalvageRules.Roll(
                Table(), "weapon_machete", null, null, 1f, 100f,
                new FixedRandomSource(0f), defId => 0, new SalvageYield[2]);
            Assert.That(result.TotalQuantity, Is.EqualTo(3));
        }

        [Test]
        public void BufferLimitStopsWritingLines()
        {
            var table = new SalvageTable();
            table.AddDef(
                "multi",
                SalvageLine.Create("wood", 2, 2),
                SalvageLine.Create("nails", 5, 5));
            var buffer = new SalvageYield[1];
            var result = SalvageRules.Roll(
                table, "multi", null, null, 1f, 100f,
                new FixedRandomSource(0f), null, buffer);
            Assert.That(result.LineCount, Is.EqualTo(1));
            Assert.That(result.TotalQuantity, Is.EqualTo(2));
            Assert.That(buffer[0].DefId, Is.EqualTo("wood"));
        }

        [Test]
        public void SalvageXpIsHalfTheCraftXp()
        {
            var recipe = new RecipeDef
            {
                Id = "r",
                WorkMinutes = 0f,
                MinLevel = 0,
                XpBase = 10f
            };
            Assert.That(SalvageRules.SalvageXp(recipe, 20f, 1f), Is.EqualTo(5f).Within(1e-5f));
        }

        [Test]
        public void PropWorkMinutesStayInRange()
        {
            Assert.That(SalvageRules.RollPropWorkMinutes(new FixedRandomSource(0f)), Is.EqualTo(20f).Within(1e-5f));
            Assert.That(SalvageRules.RollPropWorkMinutes(new FixedRandomSource(0.9999f)), Is.LessThan(90f));
            Assert.That(SalvageRules.RollPropWorkMinutes(new FixedRandomSource(0.5f)), Is.EqualTo(55f).Within(1e-4f));
        }

        [Test]
        public void PropNoiseRadiusStaysInRange()
        {
            Assert.That(SalvageRules.RollPropNoiseRadius(new FixedRandomSource(0f)), Is.EqualTo(12f).Within(1e-5f));
            Assert.That(SalvageRules.RollPropNoiseRadius(new FixedRandomSource(0.9999f)), Is.LessThan(25f));
            Assert.That(SalvageRules.RollPropNoiseRadius(new FixedRandomSource(0.5f)), Is.EqualTo(18.5f).Within(1e-4f));
        }

        [Test]
        public void PropSalvageToolsAreHammerOrBreak()
        {
            Assert.That(SalvageRules.IsPropSalvageTool("tool_hammer"), Is.True);
            Assert.That(SalvageRules.IsPropSalvageTool("tool_break"), Is.True);
            Assert.That(SalvageRules.IsPropSalvageTool("tool_saw"), Is.False);
        }
    }
}
