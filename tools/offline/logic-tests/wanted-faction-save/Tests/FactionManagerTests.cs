// Faction rules: the documented standing scale, diplomacy derived from standing, hostility, adjustment,
// and the CaptureStandings/RestoreStandings save path.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class FactionManagerTests
    {
        private FactionManager _manager;

        [SetUp]
        public void SetUp()
        {
            CoreEventBus.ResetForTests();
            _manager = FactionManagerTestKit.NewManager();
        }

        [TearDown]
        public void TearDown()
        {
            FactionManagerTestKit.DestroyManager();
            CoreEventBus.ResetForTests();
        }

        [TestCase(FactionIds.ZombieHorde, -100, FactionDiplomacyState.AtWar)]
        [TestCase(FactionIds.BanditRaiders, -60, FactionDiplomacyState.Hostile)]
        [TestCase(FactionIds.SurvivorNeutral, 0, FactionDiplomacyState.Neutral)]
        [TestCase(FactionIds.LawPolice, 0, FactionDiplomacyState.Neutral)]
        [TestCase(FactionIds.SettlementIronhaven, 40, FactionDiplomacyState.Friendly)]
        public void Awake_SeedsEachFactionRowFromItsDefinition(string factionId, int standing,
            FactionDiplomacyState diplomacy)
        {
            Assert.IsNotNull(_manager.GetFaction(factionId));
            Assert.IsTrue(_manager.TryGetStanding(factionId, out var state));
            Assert.AreEqual(standing, state.standingValue);
            Assert.AreEqual(diplomacy, state.diplomacyState);
        }

        [Test]
        public void Awake_DoesNotCreateAStandingRowForThePlayerFaction()
        {
            Assert.IsFalse(_manager.TryGetStanding(FactionIds.PlayerColony, out _));
            Assert.IsNull(_manager.GetOrCreateStanding(FactionIds.PlayerColony));
        }

        // The scale runs from the AtWar row (-100) to the Allied row (+100); SetStanding is the only writer.
        [TestCase(150, 100)]
        [TestCase(100, 100)]
        [TestCase(0, 0)]
        [TestCase(-100, -100)]
        [TestCase(-150, -100)]
        public void SetStanding_ClampsToTheDocumentedScale(int requested, int expected)
        {
            _manager.SetStanding(FactionIds.BanditRaiders, requested);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var state));
            Assert.AreEqual(expected, state.standingValue);
        }

        // Each expected pair is the shipped seed row: -100/AtWar for the horde, 40/Friendly for Ironhaven,
        // and +100/Allied for the player colony's max. (The bandit row is a KnownBug below.)
        [TestCase(FactionIds.BanditRaiders, 100, FactionDiplomacyState.Allied)]
        [TestCase(FactionIds.SettlementIronhaven, 40, FactionDiplomacyState.Friendly)]
        [TestCase(FactionIds.ZombieHorde, -100, FactionDiplomacyState.AtWar)]
        public void SetStanding_DerivesDiplomacyFromStanding(string factionId, int standing,
            FactionDiplomacyState expected)
        {
            _manager.SetStanding(factionId, standing);

            Assert.IsTrue(_manager.TryGetStanding(factionId, out var state));
            Assert.AreEqual(expected, state.diplomacyState);
        }

        // Intent: the built-in seed row is standing -60 with attitude Hostile (SeedBuiltInDefinitions:
        // "Bandit Raiders", FactionDiplomacyState.Hostile, -60). Writing that same standing back through
        // SetStanding re-derives the band and must reproduce the pair, otherwise the seeded row is not
        // stable under a no-op write or an AdjustStanding(0).
        [Test]
        [Category("KnownBug")]
        public void SetStanding_ReproducesTheSeededBanditRow()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -60);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var state));
            Assert.AreEqual(FactionDiplomacyState.Hostile, state.diplomacyState);
        }

        [Test]
        public void SetStanding_ClampingAlsoDrivesTheDiplomacyRow()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -1000);
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var hostile));
            Assert.AreEqual(-100, hostile.standingValue);
            Assert.AreEqual(FactionDiplomacyState.AtWar, hostile.diplomacyState);

            _manager.SetStanding(FactionIds.BanditRaiders, 1000);
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var allied));
            Assert.AreEqual(100, allied.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Allied, allied.diplomacyState);
        }

        [Test]
        public void AdjustStanding_AccumulatesThenClamps()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -60);

            _manager.AdjustStanding(FactionIds.BanditRaiders, -25);
            Assert.AreEqual(-85, StandingOf(FactionIds.BanditRaiders));

            _manager.AdjustStanding(FactionIds.BanditRaiders, 10);
            Assert.AreEqual(-75, StandingOf(FactionIds.BanditRaiders));

            _manager.AdjustStanding(FactionIds.BanditRaiders, 500);
            Assert.AreEqual(100, StandingOf(FactionIds.BanditRaiders));
        }

        [Test]
        public void AdjustStanding_OnAnUnknownFaction_CreatesTheRowAndAppliesTheDelta()
        {
            const string militia = "militia.river";

            Assert.IsFalse(_manager.TryGetStanding(militia, out _));

            _manager.AdjustStanding(militia, 20, "traded supplies");

            Assert.IsTrue(_manager.TryGetStanding(militia, out var state));
            Assert.AreEqual(20, state.standingValue);
            Assert.IsTrue(state.discovered);
            Assert.AreEqual("traded supplies", state.lastInteractionSummary);
        }

        [Test]
        public void AdjustStanding_OnThePlayerFaction_IsIgnored()
        {
            _manager.AdjustStanding(FactionIds.PlayerColony, 25);

            Assert.IsFalse(_manager.TryGetStanding(FactionIds.PlayerColony, out _));
            Assert.IsNull(_manager.GetOrCreateStanding(FactionIds.PlayerColony));
        }

        [Test]
        public void SetStanding_OnAnUndiscoveredFaction_MarksItDiscovered()
        {
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.SurvivorNeutral, out var before));
            Assert.IsFalse(before.discovered);

            _manager.SetStanding(FactionIds.SurvivorNeutral, 5, "shared water");

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.SurvivorNeutral, out var after));
            Assert.IsTrue(after.discovered);
            Assert.AreEqual("shared water", after.lastInteractionSummary);
        }

        [Test]
        public void SetStanding_PublishesTheBeforeAndAfterRows()
        {
            var bus = new CoreEventBus();
            CoreEventBus.Instance = bus;

            _manager.SetStanding(FactionIds.BanditRaiders, 50, "truce");

            Assert.AreEqual(1, bus.Published.Count);
            var changed = bus.Published[0] as FactionStandingChangedEvent?;
            Assert.IsTrue(changed.HasValue);
            Assert.AreEqual(FactionIds.BanditRaiders, changed.Value.FactionId);
            Assert.AreEqual(-60, changed.Value.PreviousStanding);
            Assert.AreEqual(50, changed.Value.NewStanding);
            Assert.AreEqual(FactionDiplomacyState.Hostile, changed.Value.PreviousDiplomacy);
            Assert.AreEqual(FactionDiplomacyState.Friendly, changed.Value.NewDiplomacy);
        }

        [TestCase(FactionIds.ZombieHorde, true)]
        [TestCase(FactionIds.BanditRaiders, true)]
        [TestCase(FactionIds.LawPolice, false)]
        [TestCase(FactionIds.SettlementIronhaven, false)]
        [TestCase(FactionIds.SurvivorNeutral, false)]
        [TestCase(FactionIds.PlayerColony, false)]
        [TestCase("", false)]
        public void IsHostileToPlayer_FollowsTheSeededAttitude(string factionId, bool expected)
        {
            Assert.AreEqual(expected, _manager.IsHostileToPlayer(factionId));
        }

        [Test]
        public void IsHostileToPlayer_FollowsAChangedStanding()
        {
            // The police seed is Neutral; two kill-police deltas (-25 each) take it to -50, the shipped
            // "at war" threshold constant.
            _manager.AdjustStanding(FactionIds.LawPolice, -25);
            _manager.AdjustStanding(FactionIds.LawPolice, -25);

            Assert.IsTrue(_manager.IsHostileToPlayer(FactionIds.LawPolice));
        }

        [Test]
        public void IsHostile_SameOrMissingFaction_IsFalse()
        {
            Assert.IsFalse(_manager.IsHostile(FactionIds.BanditRaiders, FactionIds.BanditRaiders));
            Assert.IsFalse(_manager.IsHostile(FactionIds.ZombieHorde, FactionIds.ZombieHorde));
            Assert.IsFalse(_manager.IsHostile(null, FactionIds.BanditRaiders));
            Assert.IsFalse(_manager.IsHostile(FactionIds.BanditRaiders, null));
            Assert.IsFalse(_manager.IsHostile("", FactionIds.BanditRaiders));
            Assert.IsFalse(_manager.IsHostile(" ", FactionIds.BanditRaiders));
        }

        [Test]
        public void IsHostile_PlayerFactionIsSymmetric()
        {
            Assert.IsTrue(_manager.IsHostile(FactionIds.PlayerColony, FactionIds.ZombieHorde));
            Assert.IsTrue(_manager.IsHostile(FactionIds.ZombieHorde, FactionIds.PlayerColony));
            Assert.IsTrue(_manager.IsHostile(FactionIds.PlayerColony, FactionIds.BanditRaiders));
            Assert.IsFalse(_manager.IsHostile(FactionIds.PlayerColony, FactionIds.SettlementIronhaven));
            Assert.IsFalse(_manager.IsHostile(FactionIds.SettlementIronhaven, FactionIds.PlayerColony));
        }

        [Test]
        public void IsHostile_NonPlayerPairFallsBackToCoarseBuckets()
        {
            Assert.IsTrue(_manager.IsHostile(FactionIds.BanditRaiders, FactionIds.ZombieHorde));
            Assert.IsTrue(_manager.IsHostile(FactionIds.SurvivorNeutral, FactionIds.ZombieHorde));
            Assert.IsTrue(_manager.IsHostile(FactionIds.SurvivorNeutral, FactionIds.BanditRaiders));
            Assert.IsFalse(_manager.IsHostile(FactionIds.SurvivorNeutral, FactionIds.SettlementIronhaven));
            Assert.IsFalse(_manager.IsHostile(FactionIds.ZombieHorde, FactionIds.ZombieHorde));
        }

        [Test]
        public void IsHostile_UnitOverloadResolvesEachUnitsFaction()
        {
            var bandit = FactionManagerTestKit.NewUnit(UnitRole.Bandit, null);
            var survivor = FactionManagerTestKit.NewUnit(UnitRole.Survivor, null);
            var zombie = FactionManagerTestKit.NewUnit(UnitRole.Zombie, null);

            Assert.IsTrue(_manager.IsHostile(bandit, survivor));
            Assert.IsTrue(_manager.IsHostile(survivor, zombie));
            // Neutral survivors and raiders are both in the Survivor-vs-Bandit coarse table.
            Assert.IsTrue(_manager.IsHostile(survivor, bandit));
            Assert.IsFalse(_manager.IsHostile(bandit, bandit));
            Assert.IsFalse(_manager.IsHostile(null, survivor));
            Assert.IsFalse(_manager.IsHostile(survivor, null));
        }

        [Test]
        public void AreUnitsHostile_WithNoManager_UsesTheCoarseUnitFaction()
        {
            var bandit = FactionManagerTestKit.NewUnit(UnitRole.Bandit, null);
            var survivor = FactionManagerTestKit.NewUnit(UnitRole.Survivor, null);

            FactionManagerTestKit.DestroyManager();

            Assert.IsTrue(FactionManager.AreUnitsHostile(bandit, survivor));
            Assert.IsFalse(FactionManager.AreUnitsHostile(survivor, survivor));
            Assert.IsFalse(FactionManager.AreUnitsHostile(null, bandit));
        }

        [Test]
        public void AreUnitsHostile_WithAManager_UsesTheManagersDiplomacy()
        {
            var player = FactionManagerTestKit.NewUnit(UnitRole.Player, null);
            var police = FactionManagerTestKit.NewUnit(UnitRole.Survivor, FactionIds.LawPolice);

            Assert.IsFalse(FactionManager.AreUnitsHostile(player, police));

            _manager.AdjustStanding(FactionIds.LawPolice, -60);

            Assert.IsTrue(FactionManager.AreUnitsHostile(player, police));
        }

        [Test]
        public void CaptureStandings_ReturnsCopies()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -20, "shot a scout");

            var captured = _manager.CaptureStandings();
            var bandit = Find(captured, FactionIds.BanditRaiders);
            Assert.IsNotNull(bandit);

            bandit.standingValue = 90;
            bandit.diplomacyState = FactionDiplomacyState.Allied;

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var live));
            Assert.AreEqual(-20, live.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, live.diplomacyState);
        }

        [Test]
        public void RestoreStandings_KeepsItsOwnCopyOfTheIncomingRows()
        {
            var incoming = new List<FactionStandingState>
            {
                new()
                {
                    factionId = FactionIds.BanditRaiders,
                    standingValue = -20,
                    diplomacyState = FactionDiplomacyState.Hostile,
                    discovered = true
                }
            };

            _manager.RestoreStandings(incoming);
            incoming[0].standingValue = 90;
            incoming[0].diplomacyState = FactionDiplomacyState.Allied;

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var live));
            Assert.AreEqual(-20, live.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, live.diplomacyState);
        }

        [Test]
        public void RestoreStandings_ReplacesTheWholeTable()
        {
            _manager.SetStanding(FactionIds.ZombieHorde, 50);
            Assert.AreEqual(50, StandingOf(FactionIds.ZombieHorde));

            _manager.RestoreStandings(new List<FactionStandingState>
            {
                new()
                {
                    factionId = FactionIds.BanditRaiders,
                    standingValue = 10,
                    diplomacyState = FactionDiplomacyState.Neutral,
                    discovered = true
                }
            });

            // The horde was not in the saved list, so it comes back at its definition default.
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.ZombieHorde, out var horde));
            Assert.AreEqual(-100, horde.standingValue);
            Assert.AreEqual(FactionDiplomacyState.AtWar, horde.diplomacyState);
        }

        [Test]
        public void RestoreStandings_Null_RebuildsTheDefaultRows()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, 80);

            _manager.RestoreStandings(null);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var bandit));
            Assert.AreEqual(-60, bandit.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, bandit.diplomacyState);
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.ZombieHorde, out var horde));
            Assert.AreEqual(-100, horde.standingValue);
        }

        [Test]
        public void CaptureThenRestore_PreservesEverySavedFieldAndTheHostility()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -20, "shot a scout");
            _manager.UpdateLastKnownRegion(FactionIds.BanditRaiders, "region.north");
            var hostilityBefore = _manager.IsHostileToPlayer(FactionIds.BanditRaiders);

            var saveData = new FactionSystemSaveData { hasData = true, standings = _manager.CaptureStandings() };
            var reloaded = JsonUtilityStandIn.RoundTrip(saveData);

            _manager.SetStanding(FactionIds.BanditRaiders, 90);
            _manager.RestoreStandings(reloaded.standings);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var restored));
            Assert.AreEqual(-20, restored.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, restored.diplomacyState);
            Assert.IsTrue(restored.discovered);
            Assert.AreEqual("region.north", restored.lastKnownRegionId);
            Assert.AreEqual("shot a scout", restored.lastInteractionSummary);
            Assert.AreEqual(hostilityBefore, _manager.IsHostileToPlayer(FactionIds.BanditRaiders));
        }

        // Intent: SetStanding holds standing inside [-100, 100] (FactionManager.cs:124). RestoreStandings is
        // the save-load path (FactionSaveProvider.OnLoad), and it stores the file's value verbatim.
        [Test]
        [Category("KnownBug")]
        public void RestoreStandings_ClampsStandingToTheDocumentedScale()
        {
            var incoming = new List<FactionStandingState>
            {
                new()
                {
                    factionId = FactionIds.BanditRaiders,
                    standingValue = 500,
                    diplomacyState = FactionDiplomacyState.Allied,
                    discovered = true
                }
            };

            _manager.RestoreStandings(incoming);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var restored));
            Assert.AreEqual(100, restored.standingValue);
        }

        private int StandingOf(string factionId)
        {
            Assert.IsTrue(_manager.TryGetStanding(factionId, out var state));
            return state.standingValue;
        }

        private static FactionStandingState Find(List<FactionStandingState> states, string factionId)
        {
            for (var i = 0; i < states.Count; i++)
            {
                if (states[i] != null && states[i].factionId == factionId) return states[i];
            }

            return null;
        }
    }
}
