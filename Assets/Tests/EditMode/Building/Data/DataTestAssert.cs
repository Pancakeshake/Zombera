// Shared assertions for the building Data tests.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    internal static class DataTestAssert
    {
        public static void Near(float expected, float actual, string message = null)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(1e-4f), message);
        }

        public static void Costs(ItemCost[] expected, ItemCost[] actual)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.Length, Is.EqualTo(expected.Length), "cost line count");
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[i].ItemId, Is.EqualTo(expected[i].ItemId), "item id at line " + i);
                Assert.That(actual[i].Count, Is.EqualTo(expected[i].Count), "count for " + expected[i].ItemId);
            }
        }

        public static int CountOf(ItemCost[] costs, string itemId)
        {
            if (costs == null)
            {
                return 0;
            }

            for (var i = 0; i < costs.Length; i++)
            {
                if (costs[i].ItemId == itemId)
                {
                    return costs[i].Count;
                }
            }

            return 0;
        }
    }
}
