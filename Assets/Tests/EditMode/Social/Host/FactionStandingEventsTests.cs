// FactionStandingEventsTests.cs
// Scope: the gameplay standing-event entry point (faction alias, player skip, quest/zombie branches) and
// the RestoreStandings police->government fold. No scene is opened, saved or dirtied.

using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Factions;

namespace Zombera.Tests.Social.Host
{
    [TestFixture]
    public sealed class FactionStandingEventsTests
    {
        [SetUp]
        public void SetUp()
        {
            FactionStandingEvents.ResetForTests();
        }

        [Test]
        public void CanonicalMapsOnlyTheObsoletePoliceId()
        {
            Assert.That(FactionIds.Canonical(FactionIds.LawPolice), Is.EqualTo(FactionIds.Government));
            Assert.That(FactionIds.Canonical(FactionIds.Government), Is.EqualTo(FactionIds.Government));
            Assert.That(FactionIds.Canonical(FactionIds.BanditRaiders), Is.EqualTo(FactionIds.BanditRaiders));
            Assert.That(FactionIds.Canonical(null), Is.EqualTo(null));
        }

        [Test]
        public void ReportKilledPoliceWithoutManagerReturnsMinusFive()
        {
            var delta = FactionStandingEvents.Report(
                StandingEventKind.Killed,
                FactionIds.LawPolice,
                FactionTierIds.PoliceOfficer,
                FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(-5));
        }

        [Test]
        public void ReportPlayerFactionReturnsZero()
        {
            var delta = FactionStandingEvents.Report(
                StandingEventKind.Killed,
                FactionIds.PlayerColony,
                FactionTierIds.PoliceOfficer,
                FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(0));
        }

        [Test]
        public void ReportNullFactionReturnsZero()
        {
            var delta = FactionStandingEvents.Report(
                StandingEventKind.Killed,
                null,
                FactionTierIds.PoliceOfficer,
                FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(0));
        }

        [Test]
        public void ReportQuestKindReturnsZeroHere()
        {
            var delta = FactionStandingEvents.Report(
                StandingEventKind.QuestCompleted,
                FactionIds.Government,
                FactionTierIds.PoliceOfficer,
                FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(0));
        }

        [Test]
        public void ReportQuestCompletedGovernmentReturnsTen()
        {
            var delta = FactionStandingEvents.ReportQuest(FactionIds.Government, true, 10);

            Assert.That(delta, Is.EqualTo(10));
        }

        [Test]
        public void ReportForNullVictimReturnsZero()
        {
            Assert.That(FactionStandingEvents.ReportFor(StandingEventKind.Killed, null), Is.EqualTo(0));
        }

        [Test]
        public void RestoreStandingsFoldsPoliceIntoGovernmentKeepingLowerStanding()
        {
            var host = new GameObject("FactionStandingEventsTests");
            host.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                var manager = host.AddComponent<FactionManager>();
                // Awake is a Unity callback and does not run in edit mode, so the seed rows are built here.
                InvokeAwake(manager);

                var saved = new List<FactionStandingState>
                {
                    new FactionStandingState
                    {
                        factionId = FactionIds.LawPolice,
                        standingValue = -30,
                        diplomacyState = FactionDiplomacyState.Hostile,
                        discovered = false
                    },
                    new FactionStandingState
                    {
                        factionId = FactionIds.Government,
                        standingValue = -10,
                        diplomacyState = FactionDiplomacyState.Suspicious,
                        discovered = true
                    }
                };

                manager.RestoreStandings(saved);

                Assert.That(manager.TryGetStanding(FactionIds.Government, out var government), Is.True);
                Assert.That(government.standingValue, Is.EqualTo(-30));
                Assert.That(government.diplomacyState, Is.EqualTo(FactionDiplomacyState.Hostile));
                Assert.That(government.discovered, Is.True);

                var captured = manager.CaptureStandings();
                var governmentCount = 0;
                var policeCount = 0;
                for (var i = 0; i < captured.Count; i++)
                {
                    var state = captured[i];
                    if (state == null) continue;
                    if (string.Equals(state.factionId, FactionIds.Government, StringComparison.Ordinal))
                        governmentCount++;
                    if (string.Equals(state.factionId, FactionIds.LawPolice, StringComparison.Ordinal))
                        policeCount++;
                }

                Assert.That(governmentCount, Is.EqualTo(1));
                Assert.That(policeCount, Is.EqualTo(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void InvokeAwake(FactionManager manager)
        {
            var method = typeof(FactionManager).GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method == null, Is.False);
            method.Invoke(manager, null);
        }
    }
}
