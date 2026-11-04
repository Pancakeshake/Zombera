// Shared livestock fixtures: a small species/feed catalog and the shipped empty species list.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    internal static class LivestockTestSupport
    {
        public const string Chicken = "chicken";
        public const string Egg = "food_egg";

        private const string FixtureJson =
            "{\"species\":[" +
            "{\"species\":\"chicken\",\"feedKgPerDay\":0.1,\"waterLPerDay\":0.2," +
            "\"product\":\"food_egg\",\"perDay\":0.8}," +
            "{\"species\":\"cow\",\"feedKgPerDay\":10,\"waterLPerDay\":30," +
            "\"product\":\"food_milk\",\"perDay\":2}]," +
            "\"feeds\":[{\"itemId\":\"mat_animal_feed\",\"kg\":1.0}," +
            "{\"itemId\":\"crop_corn\",\"kg\":0.25}]}";

        public static LivestockCatalog Fixture()
        {
            var errors = new List<string>();
            var catalog = LivestockCatalog.Parse(FixtureJson, errors);
            Assert.That(errors, Is.Empty, "fixture livestock catalog should parse cleanly");
            return catalog;
        }

        public static LivestockCatalog Shipped()
        {
            var errors = new List<string>();
            var catalog = LivestockCatalog.Parse(File.ReadAllText(TestPaths.LivestockJsonPath), errors);
            Assert.That(errors, Is.Empty, "livestock.json should parse cleanly");
            return catalog;
        }
    }
}
