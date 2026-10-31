// PLAN.md §8: found-station recognition from REAL prefab names (Props_Per_Room + Props Library).
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class FoundStationTableTests
    {
        [TestCase("GasStove_029x059x013_Black")]
        [TestCase("GasStove_085x042x014_White")]
        [TestCase("KitchenOven_061x043x055_White")]
        [TestCase("KitchenOven_066x047x070_White")]
        public void RealStoveAndOvenPrefabsMatchCookingStove(string prefabName)
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch(prefabName, out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.CookingStove));
            Assert.That(tier, Is.EqualTo(1));
        }

        [TestCase("WorkbenchEmpty_URP Variant")]
        [TestCase("WorkbenchEquiped_URP Variant")]
        [TestCase("WorkbenchNoDoors_URP Variant")]
        [TestCase("WorkbenchScreenLamp_URP Variant")]
        [TestCase("WorkbenchScreen_URP Variant")]
        [TestCase("WorkbenchTable_URP Variant")]
        public void RealWorkbenchPrefabsMatchWorkbench(string prefabName)
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch(prefabName, out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.Workbench));
            Assert.That(tier, Is.EqualTo(1));
        }

        [TestCase("MicrowaveOven_052x043x031_White")]
        [TestCase("MicrowaveOven_057x044x033_Grey")]
        public void MicrowaveOvenIsRejectedByTheMicrowaveExclusion(string prefabName)
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch(prefabName, out stationTypeId, out tier), Is.False);
            Assert.That(stationTypeId, Is.Null);

            var info = FoundStationTable.Explain(prefabName);
            Assert.That(info.Rejected, Is.True);
            Assert.That(info.RejectedBy, Is.EqualTo("microwave"));
            Assert.That(info.RejectedRuleId, Is.EqualTo("cooking_stove"));
        }

        [TestCase("KitchenExhaust_054x054x049_White")]
        [TestCase("Refrigerator_074x080x172_White")]
        [TestCase("CabinetBase_A01_042x060x092_Blue")]
        [TestCase("Chair_039x040x078_Black")]
        [TestCase("Bed_Large_178x218x108_White")]
        [TestCase("Sink_063x044x110_White")]
        [TestCase("AirBed_Large_171x227x37_Blue")]
        public void UnrelatedPrefabsDoNotMatch(string prefabName)
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch(prefabName, out stationTypeId, out tier), Is.False);
            Assert.That(tier, Is.EqualTo(0));
        }

        [Test]
        public void RangeWordNeedsTheOrangeExclusionToStayQuiet()
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch("OrangeRange_StorageUnit", out stationTypeId, out tier), Is.False);
            Assert.That(FoundStationTable.Explain("OrangeRange_StorageUnit").RejectedBy, Is.EqualTo("orange"));
        }

        [Test]
        public void MatchingIsCaseInsensitive()
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch("GASSTOVE_lowercase", out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.CookingStove));
            Assert.That(FoundStationTable.TryMatch("workbench_lowercase", out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.Workbench));
        }

        [Test]
        public void SewingRuleIsKeptEvenThoughNoRealPrefabExists()
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch("SewingTable_Wood_01", out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.SewingTable));
            Assert.That(tier, Is.EqualTo(1));

            // A portable sewing kit is an item, not a station.
            Assert.That(FoundStationTable.TryMatch("SewingKit_Portable", out stationTypeId, out tier), Is.False);
        }

        [Test]
        public void FirstRuleWinsOverALaterSewingRule()
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch("SewingWorkbench_Deluxe", out stationTypeId, out tier), Is.True);
            Assert.That(stationTypeId, Is.EqualTo(StationTypes.Workbench));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void EmptyNamesDoNotMatch(string prefabName)
        {
            string stationTypeId;
            int tier;
            Assert.That(FoundStationTable.TryMatch(prefabName, out stationTypeId, out tier), Is.False);
        }
    }
}
