// Butchery table parsing (old and new row forms), bad rows, and the cooking-level yield curve.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class ButcheryTests
    {
        [Test]
        public void ShippedButcheryTableHasThirteenCarcasses()
        {
            var table = NeedsTestSupport.Butchery();

            Assert.That(table.Count, Is.EqualTo(13));
            ButcheryRow row;
            Assert.That(table.TryGet("carcass_deer", out row), Is.True);
            Assert.That(row.Count, Is.EqualTo(3));
        }

        [Test]
        public void OldAndNewRowFormsParseToTheSameOutputs()
        {
            List<string> oldErrors;
            var oldTable = ParseRows(
                "{\"carcassItemId\":\"carcass_deer\",\"meatItemId\":\"mat_meat\",\"meatQty\":8," +
                "\"hideItemId\":\"mat_hide\",\"hideQty\":2}",
                out oldErrors);
            List<string> newErrors;
            var newTable = ParseRows(
                "{\"carcassItemId\":\"carcass_deer\",\"outputs\":[" +
                "{\"itemId\":\"mat_meat\",\"qty\":8},{\"itemId\":\"mat_hide\",\"qty\":2}]}",
                out newErrors);

            Assert.That(oldErrors, Is.Empty);
            Assert.That(newErrors, Is.Empty);

            ButcheryRow expected;
            ButcheryRow actual;
            Assert.That(oldTable.TryGet("carcass_deer", out expected), Is.True);
            Assert.That(newTable.TryGet("carcass_deer", out actual), Is.True);
            AssertOutputsEqual(expected, actual);
        }

        [Test]
        public void TableParsesRowsAndKeepsEveryOutputInOrder()
        {
            List<string> errors;
            var table = ParseRows(
                "{\"carcassItemId\":\"carcass_deer\",\"outputs\":[" +
                "{\"itemId\":\"mat_meat\",\"qty\":10},{\"itemId\":\"mat_hide\",\"qty\":2}," +
                "{\"itemId\":\"mat_bone\",\"qty\":3}]}," +
                "{\"carcassItemId\":\"carcass_rabbit\",\"meatItemId\":\"mat_meat\",\"meatQty\":1}",
                out errors);

            Assert.That(errors, Is.Empty);
            Assert.That(table.Count, Is.EqualTo(2));

            ButcheryRow deer;
            Assert.That(table.TryGet("carcass_deer", out deer), Is.True);
            Assert.That(deer.Count, Is.EqualTo(3));
            AssertOutput(deer, 0, "mat_meat", 10);
            AssertOutput(deer, 1, "mat_hide", 2);
            AssertOutput(deer, 2, "mat_bone", 3);

            ButcheryRow rabbit;
            Assert.That(table.TryGet("carcass_rabbit", out rabbit), Is.True);
            Assert.That(rabbit.Count, Is.EqualTo(1));
            AssertOutput(rabbit, 0, "mat_meat", 1);

            Assert.That(table.TryGet("not_a_carcass", out deer), Is.False);
        }

        [Test]
        public void OldFormWithOnlyAHideStillBecomesOneOutput()
        {
            List<string> errors;
            var table = ParseRows(
                "{\"carcassItemId\":\"carcass_rabbit\",\"meatItemId\":\"mat_meat\",\"meatQty\":0," +
                "\"hideItemId\":\"mat_hide\",\"hideQty\":2}",
                out errors);

            Assert.That(errors, Is.Empty);
            ButcheryRow rabbit;
            Assert.That(table.TryGet("carcass_rabbit", out rabbit), Is.True);
            Assert.That(rabbit.Count, Is.EqualTo(1));
            AssertOutput(rabbit, 0, "mat_hide", 2);
        }

        [Test]
        public void YieldAtLevel1IsSixtyPercent()
        {
            Assert.That(ButcheryRules.Yield(10, 1), Is.EqualTo(6));
            Assert.That(ButcheryRules.Yield(25, 1), Is.EqualTo(15));
        }

        [Test]
        public void YieldAtLevel100IsFull()
        {
            Assert.That(ButcheryRules.Yield(10, 100), Is.EqualTo(10));
            Assert.That(ButcheryRules.Yield(7, 100), Is.EqualTo(7));
        }

        [Test]
        public void ZeroOrNegativeBaseYieldsZero()
        {
            Assert.That(ButcheryRules.Yield(0, 50), Is.EqualTo(0));
            Assert.That(ButcheryRules.Yield(-3, 50), Is.EqualTo(0));
        }

        [Test]
        public void SmallPositiveBaseStaysAtLeastOne()
        {
            Assert.That(ButcheryRules.Yield(1, 1), Is.EqualTo(1));
            Assert.That(ButcheryRules.Yield(1, 100), Is.EqualTo(1));
            Assert.That(ButcheryRules.Yield(2, 1), Is.EqualTo(1));
            Assert.That(ButcheryRules.Yield(3, 1), Is.EqualTo(2));
        }

        [Test]
        public void ForScalesEveryOutputWithTheSameCookingCurve()
        {
            List<string> errors;
            var table = ParseRows(
                "{\"carcassItemId\":\"carcass_deer\",\"outputs\":[" +
                "{\"itemId\":\"mat_meat\",\"qty\":8},{\"itemId\":\"mat_hide\",\"qty\":2}," +
                "{\"itemId\":\"mat_bone\",\"qty\":1}]}",
                out errors);
            Assert.That(errors, Is.Empty);

            ButcheryRow row;
            Assert.That(table.TryGet("carcass_deer", out row), Is.True);

            var level1 = ButcheryRules.For(row, 1);
            Assert.That(level1.Count, Is.EqualTo(3));
            AssertOutput(level1, 0, "mat_meat", 5);
            AssertOutput(level1, 1, "mat_hide", 1);
            AssertOutput(level1, 2, "mat_bone", 1);

            var mastered = ButcheryRules.For(row, 100);
            Assert.That(mastered.Count, Is.EqualTo(3));
            AssertOutput(mastered, 0, "mat_meat", 8);
            AssertOutput(mastered, 1, "mat_hide", 2);
            AssertOutput(mastered, 2, "mat_bone", 1);
        }

        [Test]
        public void ForAnUnknownRowHasNoOutputs()
        {
            var result = ButcheryRules.For(null, 100);
            Assert.That(result.Count, Is.EqualTo(0));
        }

        [TestCase("42", "must be an object")]
        [TestCase("{\"meatItemId\":\"mat_meat\",\"meatQty\":1}", "carcassItemId is required")]
        [TestCase("{\"carcassItemId\":\"c\"}", "outputs or meatItemId is required")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatQty\":1}", "meatItemId is required")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":-1}", "meatQty")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatItemId\":\"m\"}", "meatQty")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":1,\"hideQty\":-1}", "hideQty")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":1,\"hideQty\":2}", "hideItemId is required")]
        [TestCase("{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":0}", "outputs must not be empty")]
        [TestCase("{\"carcassItemId\":\"c\",\"outputs\":[]}", "outputs must not be empty")]
        [TestCase("{\"carcassItemId\":\"c\",\"outputs\":{}}", "outputs must be an array")]
        [TestCase("{\"carcassItemId\":\"c\",\"outputs\":[{\"itemId\":\"\",\"qty\":1}]}", "itemId is required")]
        [TestCase("{\"carcassItemId\":\"c\",\"outputs\":[{\"itemId\":\"m\",\"qty\":0}]}", "qty must be one or greater")]
        [TestCase("{\"carcassItemId\":\"c\",\"outputs\":[{\"qty\":1}]}", "itemId is required")]
        public void BadRowsAreReportedAndSkipped(string row, string expected)
        {
            List<string> errors;
            var table = ParseRows(row, out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains(expected, errors[0]);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateCarcassIdIsReportedAndSkipped()
        {
            List<string> errors;
            var table = ParseRows(
                "{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":1}," +
                "{\"carcassItemId\":\"c\",\"meatItemId\":\"m\",\"meatQty\":2}",
                out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("duplicate carcassItemId 'c'", errors[0]);
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void MissingCarcassesArrayIsReported()
        {
            var errors = new List<string>();
            var table = ButcheryTable.Parse("{\"version\":1}", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("missing 'carcasses' array", errors[0]);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void InvalidJsonIsReported()
        {
            var errors = new List<string>();
            var table = ButcheryTable.Parse("{not json", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("butchery:", errors[0]);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        private static void AssertOutputsEqual(ButcheryRow expected, ButcheryRow actual)
        {
            Assert.That(actual.Count, Is.EqualTo(expected.Count));
            for (var i = 0; i < expected.Count; i++)
            {
                AssertOutput(actual, i, expected.Outputs[i].ItemId, expected.Outputs[i].Qty);
            }
        }

        private static void AssertOutput(ButcheryRow row, int index, string itemId, int qty)
        {
            Assert.That(row.Outputs[index].ItemId, Is.EqualTo(itemId));
            Assert.That(row.Outputs[index].Qty, Is.EqualTo(qty));
        }

        private static void AssertOutput(ButcheryResult result, int index, string itemId, int qty)
        {
            Assert.That(result.Outputs[index].ItemId, Is.EqualTo(itemId));
            Assert.That(result.Outputs[index].Qty, Is.EqualTo(qty));
        }

        private static ButcheryTable ParseRows(string rows, out List<string> errors)
        {
            errors = new List<string>();
            return ButcheryTable.Parse("{\"carcasses\":[" + rows + "]}", errors);
        }
    }
}
