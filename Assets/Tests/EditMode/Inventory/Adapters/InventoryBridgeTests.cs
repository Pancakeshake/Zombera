using System.Collections.Generic;
using NUnit.Framework;
using Zombera.AI;
using Zombera.Inventory;
using Zombera.Inventory.Bridges;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// Unity-compiled coverage for the I4 bridges. The offline lab excludes this folder, so the
    /// pure D4 rule has its own offline test and these assert the Unity-facing mappings.
    /// </summary>
    public sealed class InventoryBridgeTests
    {
        [SetUp]
        public void SetUp()
        {
            InventorySeams.ResetForTests();
            InventoryRuntime.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            InventorySeams.ResetForTests();
            InventoryRuntime.ResetForTests();
        }

        [Test]
        public void Seams_DefaultToNullObjects()
        {
            Assert.IsNotNull(InventorySeams.NoiseSink);
            Assert.IsNotNull(InventorySeams.TheftReporter);
            Assert.IsNotNull(InventorySeams.HouseResidency);
            Assert.IsNotNull(InventorySeams.OutbreakStageSource);

            Assert.AreEqual(0, InventorySeams.TheftReporter.ReportTheft(null, new WorldPoint(0f, 0f, 0f), 1L));
            Assert.AreEqual(0, InventorySeams.HouseResidency.CopyResidentsByStableKey("house:h", new int[4]));
            Assert.IsFalse(InventorySeams.HouseResidency.TryGetPersonAlive(7, out var alive));
            Assert.IsFalse(alive);
            Assert.IsFalse(InventorySeams.HouseResidency.TryGetHouseWealth("house:h", out var tier));
            Assert.AreEqual(0, tier);
            Assert.AreEqual(
                OutbreakStage.PreOutbreak,
                InventorySeams.OutbreakStageSource.GetStage(new WorldPoint(0f, 0f, 0f)));
        }

        [Test]
        public void Install_SameInstanceTwice_BumpsTheVersionOnce()
        {
            var sink = new FakeNoiseSink();
            var before = InventorySeams.Version;

            InventorySeams.InstallNoiseSink(sink);
            var afterFirst = InventorySeams.Version;
            InventorySeams.InstallNoiseSink(sink);

            Assert.AreEqual(before + 1, afterFirst);
            Assert.AreEqual(afterFirst, InventorySeams.Version);
            Assert.AreSame(sink, InventorySeams.NoiseSink);
        }

        [Test]
        public void InventoryWorld_RebuildsSearch_WhenASeamChanges()
        {
            InventoryWorld.Reset();
            var first = InventoryWorld.Search;

            InventorySeams.InstallNoiseSink(new FakeNoiseSink());
            var second = InventoryWorld.Search;

            Assert.AreNotSame(first, second);
            Assert.AreEqual(InventorySeams.Version, InventoryWorld.BuiltSeamVersion);
            InventoryWorld.Reset();
        }

        [Test]
        public void OutbreakPhase_MapsToTheDocumentedStageTable()
        {
            Assert.AreEqual(OutbreakStage.PreOutbreak, PopulationOutbreakStageSource.MapPhase(OutbreakPhase.Dormant));
            Assert.AreEqual(OutbreakStage.PreOutbreak, PopulationOutbreakStageSource.MapPhase(OutbreakPhase.Incipient));
            Assert.AreEqual(OutbreakStage.Outbreak, PopulationOutbreakStageSource.MapPhase(OutbreakPhase.Escalating));
            Assert.AreEqual(OutbreakStage.Collapse, PopulationOutbreakStageSource.MapPhase(OutbreakPhase.Saturated));
        }

        [Test]
        public void CityCounts_OverrideThePhase_OnceCiviliansGoMissing()
        {
            Assert.IsFalse(PopulationOutbreakStageSource.TryMapCityCounts(0, 0, 0, out _));

            Assert.IsTrue(PopulationOutbreakStageSource.TryMapCityCounts(10, 0, 0, out var collapsed));
            Assert.AreEqual(OutbreakStage.Collapse, collapsed);

            Assert.IsTrue(PopulationOutbreakStageSource.TryMapCityCounts(10, 7, 1, out var outbreak));
            Assert.AreEqual(OutbreakStage.Outbreak, outbreak);

            Assert.IsFalse(PopulationOutbreakStageSource.TryMapCityCounts(10, 8, 2, out _));
        }

        [Test]
        public void BakedOutfitCopy_SkipsHairAndBeard_AndKeepsEquipSlots()
        {
            var slots = new List<BakedBodyOutfitSlot>
            {
                new BakedBodyOutfitSlot("Hair", "MaleShortHair_M_Recipe", "MaleShortHair"),
                new BakedBodyOutfitSlot("Beard", "MaleBeard_M_Recipe", "MaleBeard"),
                new BakedBodyOutfitSlot("Chest", "White_Shirt_M_Recipe", "White_Shirt"),
                new BakedBodyOutfitSlot("Feet", "Camo_Boots_M_Recipe", "Camo_Boots")
            };
            var into = new List<CorpseOutfitSlot>();

            BakedBodyCorpseOutfitSource.CopyEquipSlots(slots, into);

            Assert.AreEqual(2, into.Count);
            Assert.AreEqual("Chest", into[0].Slot);
            Assert.AreEqual("Feet", into[1].Slot);
            Assert.IsTrue(BakedBodyCorpseOutfitSource.IsSkipped("Hair"));
            Assert.IsTrue(BakedBodyCorpseOutfitSource.IsSkipped("beard"));
        }

        [Test]
        public void HouseResidency_CountsCollapsedAndFledAsLiving_ButNotTurnedOrDead()
        {
            Assert.IsTrue(PopulationHouseResidency.IsLiving(PersonState.Alive));
            Assert.IsTrue(PopulationHouseResidency.IsLiving(PersonState.Sheltering));
            Assert.IsTrue(PopulationHouseResidency.IsLiving(PersonState.Infected));
            Assert.IsTrue(PopulationHouseResidency.IsLiving(PersonState.Collapsed));
            Assert.IsTrue(PopulationHouseResidency.IsLiving(PersonState.Fled));
            Assert.IsFalse(PopulationHouseResidency.IsLiving(PersonState.Turned));
            Assert.IsFalse(PopulationHouseResidency.IsLiving(PersonState.Dead));

            Assert.IsTrue(HouseResidencyRules.IsUninhabited(3, 0));
            Assert.IsFalse(HouseResidencyRules.IsUninhabited(0, 0));
            Assert.IsFalse(HouseResidencyRules.IsUninhabited(3, 1));
        }

        [Test]
        public void SeamKeys_OnlyPersonPackedKeysReachTheWitnessLedger()
        {
            var personKey = (1L << 32) | 42L;
            Assert.AreEqual(personKey, InventorySeamKeys.ToPerceptionVictimKey(personKey));
            Assert.AreEqual(0L, InventorySeamKeys.ToPerceptionVictimKey(0L));
            Assert.AreEqual(0L, InventorySeamKeys.ToPerceptionVictimKey((2L << 32) | 7L));
        }

        private sealed class FakeNoiseSink : ISearchNoiseSink
        {
            public void Publish(WorldPoint p, float radiusM, object source)
            {
            }
        }
    }
}
