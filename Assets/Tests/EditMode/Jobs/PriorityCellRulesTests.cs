using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class PriorityCellRulesTests
    {
        [Test]
        public void NumbersCycleForwardWrapsThroughOff()
        {
            Assert.AreEqual(2, PriorityCellRules.Next(1, true));
            Assert.AreEqual(3, PriorityCellRules.Next(2, true));
            Assert.AreEqual(4, PriorityCellRules.Next(3, true));
            Assert.AreEqual(0, PriorityCellRules.Next(4, true));
            Assert.AreEqual(1, PriorityCellRules.Next(0, true));
        }

        [Test]
        public void NumbersCycleBackwardWrapsThroughOff()
        {
            Assert.AreEqual(1, PriorityCellRules.Next(2, false));
            Assert.AreEqual(2, PriorityCellRules.Next(3, false));
            Assert.AreEqual(3, PriorityCellRules.Next(4, false));
            Assert.AreEqual(4, PriorityCellRules.Next(0, false));
            Assert.AreEqual(0, PriorityCellRules.Next(1, false));
        }

        [Test]
        public void FullCycleBothDirections()
        {
            var forward = new List<int>();
            var value = 1;
            for (var i = 0; i < 10; i++)
            {
                forward.Add(value);
                value = PriorityCellRules.Next(value, true);
            }

            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 0, 1, 2, 3, 4, 0 }, forward);

            var backward = new List<int>();
            value = 1;
            for (var i = 0; i < 10; i++)
            {
                backward.Add(value);
                value = PriorityCellRules.Next(value, false);
            }

            CollectionAssert.AreEqual(new[] { 1, 0, 4, 3, 2, 1, 0, 4, 3, 2 }, backward);
        }

        [Test]
        public void SimpleModeTogglesOffAndThree()
        {
            Assert.AreEqual(3, PriorityCellRules.NextSimple(0));
            Assert.AreEqual(0, PriorityCellRules.NextSimple(3));
            Assert.AreEqual(0, PriorityCellRules.NextSimple(1));
            Assert.AreEqual(0, PriorityCellRules.NextSimple(2));
            Assert.AreEqual(0, PriorityCellRules.NextSimple(4));
        }

        [Test]
        public void SimpleModeIgnoresDirection()
        {
            Assert.AreEqual(3, PriorityCellRules.NextFor(PriorityMode.Simple, 0, true));
            Assert.AreEqual(3, PriorityCellRules.NextFor(PriorityMode.Simple, 0, false));
            Assert.AreEqual(0, PriorityCellRules.NextFor(PriorityMode.Simple, 2, true));
        }

        [Test]
        public void SimpleDisplayMapsAnyOnToThree()
        {
            Assert.AreEqual(0, PriorityCellRules.DisplayValue(PriorityMode.Simple, 0));
            Assert.AreEqual(3, PriorityCellRules.DisplayValue(PriorityMode.Simple, 1));
            Assert.AreEqual(3, PriorityCellRules.DisplayValue(PriorityMode.Simple, 4));
            Assert.AreEqual(1, PriorityCellRules.DisplayValue(PriorityMode.Numbers, 1));
        }

        [Test]
        public void ClickingOneIsAPlayerSet()
        {
            var profile = new MemberJobProfile();
            profile.SetGenerated(JobColumns.GuardIndex, 3);

            profile.SetByPlayer(JobColumns.GuardIndex, PriorityCellRules.Next(0, true));

            Assert.AreEqual(1, profile.Priorities[JobColumns.GuardIndex]);
            Assert.IsTrue(profile.IsPlayerSet(JobColumns.GuardIndex));
        }

        [Test]
        public void GeneratorNeverKeepsAPlayerOne()
        {
            var profile = new MemberJobProfile();
            profile.SetByPlayer(JobColumns.GuardIndex, 1);

            profile.SetGenerated(JobColumns.GuardIndex, 1);

            Assert.AreEqual(2, profile.Priorities[JobColumns.GuardIndex]);
            Assert.IsFalse(profile.IsPlayerSet(JobColumns.GuardIndex));
        }

        [Test]
        public void ColumnFillSkipsTheLeader()
        {
            var leaders = new[] { false, true, false, false };
            var writes = new List<string>();
            var count = PriorityCellRules.FillColumn(JobColumns.ConstructIndex, 2, leaders,
                (row, column, value) => writes.Add(row + ":" + column + ":" + value));

            Assert.AreEqual(3, count);
            CollectionAssert.AreEqual(new[] { "0:3:2", "2:3:2", "3:3:2" }, writes);
        }

        [Test]
        public void ColumnFillValueIsTheClickedCellsNextValue()
        {
            Assert.AreEqual(2, PriorityCellRules.ColumnFillValue(PriorityMode.Numbers, 1, true));
            Assert.AreEqual(0, PriorityCellRules.ColumnFillValue(PriorityMode.Numbers, 4, true));
            Assert.AreEqual(3, PriorityCellRules.ColumnFillValue(PriorityMode.Simple, 0, true));
        }

        [Test]
        public void ColumnFillRejectsOutOfRangeColumn()
        {
            var count = PriorityCellRules.FillColumn(-1, 2, new[] { false }, (row, column, value) => { });
            Assert.AreEqual(0, count);
            count = PriorityCellRules.FillColumn(JobColumns.Count, 2, new[] { false }, (row, column, value) => { });
            Assert.AreEqual(0, count);
        }
    }
}
