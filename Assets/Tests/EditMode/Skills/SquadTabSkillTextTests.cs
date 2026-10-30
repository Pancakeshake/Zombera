using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.UI;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     Coverage for the squad-tab skill text of the perception skills: every <see cref="UnitStatKey" />
    ///     must render, and Thieving/Takedown must actually read the unit's level.
    /// </summary>
    /// <remarks>
    ///     The two switches in <see cref="SquadTabUnitStatsController" /> deliberately have no catch-all, so a
    ///     missing arm throws <c>SwitchExpressionException</c> rather
    ///     than rendering placeholder text. Reflecting over the enum here is what turns a future added stat
    ///     into a failing test instead of a crash the first time somebody opens that skill.
    /// </remarks>
    [TestFixture]
    public sealed class SquadTabSkillTextTests
    {
        private GameObject _statsObject;
        private UnitStats _stats;

        [SetUp]
        public void SetUp()
        {
            _statsObject = new GameObject("SquadTabSkillTextTests");
            _stats = _statsObject.AddComponent<UnitStats>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_statsObject != null) UnityEngine.Object.DestroyImmediate(_statsObject);
            _statsObject = null;
            _stats = null;
        }

        private static void AssertTextPresent(string text, UnitStatKey key, string kind)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(text), $"{key} has no {kind} text.");
        }

        [Test]
        public void EveryUnitStatKeyHasHowToAndEffectsText()
        {
            foreach (UnitStatKey key in Enum.GetValues(typeof(UnitStatKey)))
            {
                var howTo = SquadTabUnitStatsController.GetHowToLevelText(key);
                AssertTextPresent(howTo, key, "how-to-level");

                var effects = SquadTabUnitStatsController.GetEffectsText(key, _stats, null);
                AssertTextPresent(effects, key, "effects");
            }
        }

        [Test]
        public void ThievingAndTakedownEffectsReadTheLevel()
        {
            _stats.SetStat(UnitStatKey.Thieving, UnitStats.MinSkillLevel);
            _stats.SetStat(UnitStatKey.Takedown, UnitStats.MinSkillLevel);
            var thievingAtOne = SquadTabUnitStatsController.GetEffectsText(UnitStatKey.Thieving, _stats, null);
            var takedownAtOne = SquadTabUnitStatsController.GetEffectsText(UnitStatKey.Takedown, _stats, null);

            _stats.SetStat(UnitStatKey.Thieving, UnitStats.MaxSkillLevel);
            _stats.SetStat(UnitStatKey.Takedown, UnitStats.MaxSkillLevel);
            var thievingAtMax = SquadTabUnitStatsController.GetEffectsText(UnitStatKey.Thieving, _stats, null);
            var takedownAtMax = SquadTabUnitStatsController.GetEffectsText(UnitStatKey.Takedown, _stats, null);

            Assert.AreNotEqual(thievingAtOne, thievingAtMax,
                "The Thieving effects text must change between level 1 and level 100.");
            Assert.AreNotEqual(takedownAtOne, takedownAtMax,
                "The Takedown effects text must change between level 1 and level 100.");
        }
    }
}
