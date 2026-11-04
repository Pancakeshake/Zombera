// Shipped body/food tables: defaults, every food id, meal quality and bad-row reporting.
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodyTableTests
    {
        [Test]
        public void FoodsJsonParsesWithNoErrorsAndEveryListedId()
        {
            var table = NeedsTestSupport.Foods();
            var ids = new[]
            {
                "food_canned", "food_canned_soup", "food_coffee", "food_crackers", "food_dried_meat",
                "food_energy_bar", "food_pasta_box", "food_rice_bag", "food_water", "food_purified_water",
                "mat_dirty_water", "crop_potato", "crop_carrot", "crop_corn", "crop_tomato",
                "food_cooked_meat", "food_egg", "food_milk", "food_canned_stew", "food_roast_potato",
                "food_vegetable_soup", "food_corn_bread", "food_tomato_stew"
            };

            Assert.That(table.Count, Is.EqualTo(ids.Length));
            for (var i = 0; i < ids.Length; i++)
            {
                FoodValue value;
                Assert.That(table.TryGet(ids[i], out value), Is.True, ids[i]);
            }

            FoodValue canned;
            Assert.That(table.TryGet("food_canned", out canned), Is.True);
            Assert.That(canned.Kcal, Is.EqualTo(400f).Within(0.0001f));
            Assert.That(canned.WaterL, Is.EqualTo(0.1f).Within(0.0001f));
            Assert.That(canned.Dirty, Is.False);

            FoodValue dirty;
            Assert.That(table.TryGet("mat_dirty_water", out dirty), Is.True);
            Assert.That(dirty.Kcal, Is.EqualTo(0f));
            Assert.That(dirty.WaterL, Is.EqualTo(1f));
            Assert.That(dirty.Dirty, Is.True);

            FoodValue egg;
            Assert.That(table.TryGet("food_egg", out egg), Is.True);
            Assert.That(egg.Kcal, Is.EqualTo(75f).Within(0.0001f));
            Assert.That(egg.WaterL, Is.EqualTo(0.04f).Within(0.0001f));

            FoodValue milk;
            Assert.That(table.TryGet("food_milk", out milk), Is.True);
            Assert.That(milk.Kcal, Is.EqualTo(640f).Within(0.0001f));
            Assert.That(milk.WaterL, Is.EqualTo(0.87f).Within(0.0001f));

            FoodValue meat;
            Assert.That(table.TryGet("mat_meat", out meat), Is.False);
            Assert.That(table.TryGet("not_a_food", out meat), Is.False);
        }

        [Test]
        public void MealQualityScalesKcalButNotWater()
        {
            var table = NeedsTestSupport.Foods();
            FoodValue canned;
            Assert.That(table.TryGet("food_canned", out canned), Is.True);

            var better = canned.WithMealQuality(1.5f);

            Assert.That(better.Id, Is.EqualTo("food_canned"));
            Assert.That(better.Kcal, Is.EqualTo(600f).Within(0.0001f));
            Assert.That(better.WaterL, Is.EqualTo(canned.WaterL).Within(0.0001f));
            Assert.That(better.Dirty, Is.EqualTo(canned.Dirty));
        }

        [Test]
        public void BodyJsonEqualsCodeDefaults()
        {
            var errors = new List<string>();
            var parsed = BodyTuning.Parse(File.ReadAllText(TestPaths.BodyJsonPath), errors);
            Assert.That(errors, Is.Empty);

            var defaults = new BodyTuning();
            var fields = typeof(BodyTuning).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.That(fields.Length, Is.GreaterThan(0));
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(float))
                {
                    continue;
                }

                var expected = (float)fields[i].GetValue(defaults);
                var actual = (float)fields[i].GetValue(parsed);
                Assert.That(actual, Is.EqualTo(expected).Within(0.0001f), fields[i].Name);
            }
        }

        [Test]
        public void BodyTuningReportsBadJsonAndKeepsDefaults()
        {
            var errors = new List<string>();
            var tuning = BodyTuning.Parse("{not json", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("body:", errors[0]);
            Assert.That(tuning.FedCapKcal, Is.EqualTo(2500f));
        }

        [TestCase("42", "must be an object")]
        [TestCase("{\"kcal\":1,\"waterL\":0}", "id is required")]
        [TestCase("{\"id\":\"x\",\"kcal\":-1,\"waterL\":0}", "kcal")]
        [TestCase("{\"id\":\"x\",\"kcal\":1,\"waterL\":-1}", "waterL")]
        [TestCase("{\"id\":\"x\",\"waterL\":0}", "kcal")]
        [TestCase("{\"id\":\"x\",\"kcal\":1}", "waterL")]
        [TestCase("{\"id\":\"x\",\"kcal\":1,\"waterL\":0,\"dirty\":\"yes\"}", "dirty")]
        public void BadFoodRowsAreReportedAndSkipped(string row, string expected)
        {
            List<string> errors;
            var table = ParseRows(row, out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains(expected, errors[0]);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateFoodIdIsReportedAndSkipped()
        {
            List<string> errors;
            var table = ParseRows("{\"id\":\"x\",\"kcal\":1,\"waterL\":0},{\"id\":\"x\",\"kcal\":2,\"waterL\":0}", out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("duplicate id 'x'", errors[0]);
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void MissingFoodsArrayIsReported()
        {
            var errors = new List<string>();
            var table = FoodTable.Parse("{\"version\":1}", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("missing 'foods' array", errors[0]);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void FoodRootArrayIsAccepted()
        {
            var errors = new List<string>();
            var table = FoodTable.Parse("[{\"id\":\"x\",\"kcal\":1,\"waterL\":0}]", errors);

            Assert.That(errors, Is.Empty);
            Assert.That(table.Count, Is.EqualTo(1));
        }

        private static FoodTable ParseRows(string rows, out List<string> errors)
        {
            errors = new List<string>();
            return FoodTable.Parse("{\"foods\":[" + rows + "]}", errors);
        }
    }
}
