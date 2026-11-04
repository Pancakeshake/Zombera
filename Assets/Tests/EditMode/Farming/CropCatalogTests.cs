// Tests: the shipped crops.json parses cleanly and every bad-row rule is reported and skipped.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class CropCatalogTests
    {
        [Test]
        public void ShippedCropsParseWithNoErrorsAndFourCrops()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);

            Assert.That(errors, Is.Empty);
            Assert.That(catalog.All.Count, Is.EqualTo(4));
            AssertCrop(catalog, "potato", 5, 8, 2);
            AssertCrop(catalog, "carrot", 4, 6, 2);
            AssertCrop(catalog, "corn", 7, 10, 3);
            AssertCrop(catalog, "tomato", 6, 7, 2);
        }

        [Test]
        public void DuplicateIdIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", 5, 8, 2) + "," + Row("potato", 5, 8, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("duplicate id 'potato'", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(1));
        }

        [Test]
        public void EmptyIdIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row(string.Empty, 5, 8, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("id is required", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void ZeroGrowthIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", 0, 8, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("growthGameDays", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void NegativeGrowthIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", -2, 8, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("growthGameDays", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void ZeroYieldIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", 5, 0, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("baseYield", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void NegativeYieldIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", 5, -1, 2), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("baseYield", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void NegativeSeedsIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow(Row("potato", 5, 8, -1), out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("seedsBack", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void MalformedRowIsReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow("42", out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("must be an object", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void MissingCropsArrayIsReported()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse("{\"version\":1}", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("missing 'crops' array", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void InvalidJsonIsReported()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse("{not json", errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("catalog:", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        [Test]
        public void MissingFieldsAreReportedAndSkipped()
        {
            List<string> errors;
            var catalog = ParseRow("{\"id\":\"potato\",\"displayName\":\"Potato\"}", out errors);

            Assert.That(errors.Count, Is.EqualTo(1));
            StringAssert.Contains("growthGameDays", errors[0]);
            Assert.That(catalog.All.Count, Is.EqualTo(0));
        }

        private static CropCatalog ParseRow(string row, out List<string> errors)
        {
            errors = new List<string>();
            return CropCatalog.Parse("{\"crops\":[" + row + "]}", errors);
        }

        private static string Row(string id, int growthGameDays, int baseYield, int seedsBack)
        {
            return "{\"id\":\"" + id + "\",\"displayName\":\"Test\",\"seedItemId\":\"seed_" + id +
                   "\",\"cropItemId\":\"crop_" + id + "\",\"growthGameDays\":" + growthGameDays +
                   ",\"baseYield\":" + baseYield + ",\"seedsBack\":" + seedsBack + "}";
        }

        private static void AssertCrop(CropCatalog catalog, string id, int growthDays, int baseYield, int seedsBack)
        {
            CropDef def;
            Assert.That(catalog.TryGet(id, out def), Is.True, id);
            Assert.That(def.Id, Is.EqualTo(id));
            Assert.That(def.GrowthGameDays, Is.EqualTo(growthDays));
            Assert.That(def.BaseYield, Is.EqualTo(baseYield));
            Assert.That(def.SeedsBack, Is.EqualTo(seedsBack));
            Assert.That(def.SeedItemId, Is.EqualTo("seed_" + id));
            Assert.That(def.CropItemId, Is.EqualTo("crop_" + id));
            Assert.That(def.GrowthHoursTotal, Is.EqualTo(growthDays * 24d));
        }
    }
}
