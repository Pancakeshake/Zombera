// C3 save-shape guards: JsonUtility has no offline implementation, so a reflection walk proves the
// DTOs only contain shapes it can serialize, and one deliberately bad control proves the walk bites.
// The System.Text.Json roundtrip lives in tools/offline-crafting/tests (Unity has no STJ in 4.6.1).
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftingSaveShapeTests
    {
        [Serializable]
        private sealed class BadShape
        {
            public Dictionary<string, int> Lookup = new Dictionary<string, int>();
            public IComparable Contract;
            public int? Optional;
            public List<PlainItem> Plain = new List<PlainItem>();
            public PropertyOnly Property = new PropertyOnly();
        }

        private sealed class PlainItem
        {
            public int Value;
        }

        [Serializable]
        private sealed class PropertyOnly
        {
            public int Value { get; set; }
        }

        [Test]
        public void CraftingSaveData_HasNoJsonUtilityDropouts()
        {
            var problems = JsonUtilityShape.FindProblems(typeof(CraftingSaveData));
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void ReflectionWalker_ReportsEveryControlOffence()
        {
            var problems = JsonUtilityShape.FindProblems(typeof(BadShape));

            Assert.That(problems.Count, Is.GreaterThanOrEqualTo(5), string.Join("\n", problems));
            StringAssert.Contains("Dictionary", ProblemText(problems));
            StringAssert.Contains("interface/abstract", ProblemText(problems));
            StringAssert.Contains("nullable", ProblemText(problems));
            StringAssert.Contains("not [Serializable]", ProblemText(problems));
            StringAssert.Contains("property-only", ProblemText(problems));
        }

        [Test]
        public void OldSaveVersion_IsBelowCurrentAndNotInitialized()
        {
            var old = new CraftingSaveData();

            Assert.That(CraftingSaveData.CurrentVersion, Is.EqualTo(2));
            Assert.That(old.version, Is.EqualTo(0), "version must not have an initializer");
            Assert.That(old.version, Is.LessThan(CraftingSaveData.CurrentVersion));
            Assert.That(old.world, Is.Not.Null);
        }

        private static string ProblemText(List<string> problems)
        {
            return string.Join("\n", problems);
        }
    }
}
