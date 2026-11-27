using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The player's own house has no NPC family. Covers the two entry points the brief names: ownership known
    ///     before generation (the house is never seeded) and ownership arriving afterwards (eviction, then a
    ///     delta save/load round-trip).
    /// </summary>
    [TestFixture]
    public sealed class PopulationOwnershipTests
    {
        [Test]
        public void AnOwnedHouseIsNeverSeeded()
        {
            var houses = PopulationTestFixture.Houses();
            MarkOwned(houses, 0, true);

            var result = PopulationTestFixture.Generate(houses);
            var store = result.Store;

            Assert.That(result.OwnedResidentialHouses, Is.EqualTo(1));
            Assert.That(result.ResidentialHouses, Is.EqualTo(PopulationTestFixture.ResidentialHouseCount));
            Assert.That(CountHomedAt(store, 0), Is.Zero, "an owned house must not receive residents");
            Assert.That(CountHouseholdsAt(store, 0), Is.Zero, "an owned house must not receive a household");
            Assert.That(OwnedHouseExclusion.CountInside(store, houses, 0), Is.Zero,
                "no record may be seeded inside the owned house + 3 m, even a street record of another family");
            Assert.That(result.Persons, Is.GreaterThan(0), "the rest of the city is still generated");
        }

        [Test]
        public void SeedTimeOwnedHouseClampsAnOtherwiseInsideRecord()
        {
            var houses = PopulationTestFixture.Houses();
            // A central lot: the density sampler puts other families' records around it, so the seed-time clamp
            // has something real to move rather than an empty corner.
            MarkOwned(houses, 27, true);
            var result = PopulationTestFixture.Generate(houses);
            var store = result.Store;

            Assert.That(OwnedHouseExclusion.CountInside(store, houses), Is.Zero);
            Assert.That(store.OwnedHouseExclusionMoves, Is.GreaterThan(0),
                "the central owned house must actually have clamped records at seed time");
            Assert.That(store.PersonCount, Is.EqualTo(result.Persons), "clamping never deletes a record");
        }

        [Test]
        public void LateOwnershipEvictsFledAndConservesEveryRecord()
        {
            var houses = PopulationTestFixture.Houses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var counts = new int[PopulationStates.Count];
            var before = store.CollectStateCounts(counts);
            var evictedHouseholdMembers = HouseholdSizeAt(store, 0);

            var change = store.OnHouseOwnershipChanged(houses, 0, true);

            Assert.That(change.Applied, Is.True);
            Assert.That(houses[0].OwnedByPlayer, Is.True, "the house record must carry the new state");
            Assert.That(change.HouseholdsEvicted, Is.GreaterThan(0));
            Assert.That(change.MembersEvicted, Is.EqualTo(evictedHouseholdMembers));
            Assert.That(change.MembersRemaining, Is.Zero, "no member may stay homed in the owned house");
            Assert.That(CountHomedAt(store, 0), Is.Zero);
            Assert.That(CountHouseholdsAt(store, 0), Is.Zero);
            Assert.That(change.MembersFled, Is.EqualTo(change.MembersEvicted),
                "every house in the fixture is occupied, so there is no free residential house to rehome into");
            Assert.That(change.MembersRehomed, Is.Zero);
            Assert.That(change.Conserved, Is.True);
            Assert.That(store.PersonCount, Is.EqualTo(before), "nobody may be deleted");
            Assert.That(store.CollectStateCounts(counts), Is.EqualTo(before));
        }

        [Test]
        public void LateOwnershipClampsEveryRecordInsideTheHouse()
        {
            var houses = PopulationTestFixture.Houses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var house = houses[0];
            PlaceInside(store, 0, house.X, house.Z);

            var change = store.OnHouseOwnershipChanged(houses, 0, true);

            Assert.That(OwnedHouseExclusion.CountInside(store, houses, 0), Is.Zero);
            Assert.That(change.Exclusion.Moved, Is.GreaterThan(0));
            Assert.That(OwnedHouseExclusion.IsInside(house, store.X[0], store.Z[0]), Is.False);
            Assert.That(store.CellId[0], Is.EqualTo(store.Field.CellIndexAt(store.X[0], store.Z[0])),
                "the cell index must follow the clamped position");
        }

        [Test]
        public void TurnedMemberInsideTheOwnedHouseIsMovedAndKeepsItsState()
        {
            var houses = PopulationTestFixture.Houses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var house = houses[0];
            var victim = store.MemberStart[0];
            store.State[victim] = (int)PersonState.Turned;
            store.HomeHouseId[victim] = 0;
            PlaceInside(store, victim, house.X, house.Z);

            var change = store.OnHouseOwnershipChanged(houses, 0, true);

            Assert.That(store.State[victim], Is.EqualTo((int)PersonState.Turned), "the clamp never changes state");
            Assert.That(store.HomeHouseId[victim], Is.EqualTo(HouseOwnership.NoHouse),
                "a state-kept member still leaves the owned house record");
            Assert.That(change.Exclusion.Turned, Is.GreaterThan(0));
            Assert.That(OwnedHouseExclusion.IsInside(house, store.X[victim], store.Z[victim]), Is.False);
            Assert.That(change.Conserved, Is.True);
        }

        [Test]
        public void TheClampUsesTheNearestEdgeOfTheRotatedFootprint()
        {
            var house = new HouseRecord
            {
                Kind = HouseKind.Residential,
                X = 100f,
                Z = 50f,
                FootprintX = 10f,
                FootprintZ = 20f,
                YawDegrees = 90f,
                OwnedByPlayer = true
            };
            var store = new PopulationStore();
            store.AddPerson(0, 0, HouseOwnership.NoHouse, 1, (int)PersonState.Turned, 0, 100f, 50f, 0f, 0);
            var houses = new List<HouseRecord> { house };

            var result = OwnedHouseExclusion.Apply(store, houses);

            Assert.That(result.Moved, Is.EqualTo(1));
            Assert.That(OwnedHouseExclusion.IsInside(house, store.X[0], store.Z[0]), Is.False);
            // At yaw 90 the 10 m footprint is along Z and the 20 m footprint is along X. The smaller penetration
            // is local X (5 + 3), so the clamp moves that axis to 8 + epsilon, which is world -Z for this yaw.
            Assert.That(store.Z[0], Is.EqualTo(50f - 8.01f).Within(0.001f));
            Assert.That(store.X[0], Is.EqualTo(100f).Within(0.001f));
        }

        [Test]
        public void FreeResidentialHouseReceivesTheFamilyInsteadOfFled()
        {
            var houses = PopulationTestFixture.Houses();
            MarkOwned(houses, 0, true);
            var store = PopulationTestFixture.Generate(houses).Store;
            MarkOwned(houses, 0, false);

            var firstHousehold = FirstHouseholdAt(store, 1);
            var firstHouseholdSize = firstHousehold >= 0 ? store.MemberCount[firstHousehold] : 0;
            var change = store.OnHouseOwnershipChanged(houses, 1, true);

            Assert.That(change.MembersRehomed, Is.EqualTo(firstHouseholdSize));
            Assert.That(change.MembersRehomed + change.MembersFled, Is.EqualTo(change.MembersEvicted),
                "only the free house can take a household; the rest flee");
            Assert.That(change.MembersRemaining, Is.Zero);
            Assert.That(CountHomedAt(store, 1), Is.Zero);
            Assert.That(CountHouseholdsAt(store, 0), Is.EqualTo(1), "the free house takes the first household");
            Assert.That(CountHomedAt(store, 0), Is.EqualTo(firstHouseholdSize));
            Assert.That(change.Conserved, Is.True);
        }

        [Test]
        public void HouseholdWithNoLivingMembersDoesNotTakeTheOnlyFreeHome()
        {
            var houses = PopulationTestFixture.Houses().GetRange(0, 2);
            var store = new PopulationStore();
            store.AddPerson(0, 0, 0, 0, (int)PersonState.Turned, 0, 0f, 0f, 0f, 0);
            store.AddHousehold(0, 0, 0, 1, false, (int)HouseholdState.Overrun);
            store.AddPerson(1, 1, 0, 0, (int)PersonState.Alive, 0, 0f, 0f, 0f, 0);
            store.AddHousehold(0, 0, 1, 1, false, (int)HouseholdState.Safe);

            var change = store.OnHouseOwnershipChanged(houses, 0, true);

            Assert.That(store.HouseholdHouseId[0], Is.EqualTo(HouseOwnership.NoHouse));
            Assert.That(store.HomeHouseId[1], Is.EqualTo(1));
            Assert.That(change.MembersRehomed, Is.EqualTo(1));
            Assert.That(change.MembersFled, Is.Zero);
            Assert.That(change.Conserved, Is.True);
        }

        [Test]
        public void RehousedShelteringResidentBecomesExposed()
        {
            var houses = PopulationTestFixture.Houses().GetRange(0, 2);
            var store = new PopulationStore();
            var historicalFlag = (int)PersonFlags.Barricaded;
            store.AddPerson(0, 0, 0, 0, (int)PersonState.Sheltering, 0, 0f, 0f, 0f, historicalFlag);
            store.AddHousehold(0, 0, 0, 1, true, (int)HouseholdState.Barricaded);

            var change = store.OnHouseOwnershipChanged(houses, 0, true);

            Assert.That(change.MembersRehomed, Is.EqualTo(1));
            Assert.That(store.HomeHouseId[0], Is.EqualTo(1));
            Assert.That(PopulationStates.IsCellExposed(store.State[0]), Is.True);
            Assert.That(store.Barricaded[0], Is.False);
            Assert.That(store.Flags[0], Is.EqualTo(historicalFlag));
        }

        [Test]
        public void LateEvictionSurvivesDeltaSaveLoad()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var house = houses[0];
            PlaceInside(store, 0, house.X, house.Z);
            var change = store.OnHouseOwnershipChanged(houses, 0, true);
            Assert.That(change.MembersFled, Is.GreaterThan(0));
            Assert.That(change.Exclusion.Moved, Is.GreaterThan(0));
            var movedX = store.X[0];
            var movedZ = store.Z[0];
            Assert.That(OwnedHouseExclusion.IsInside(house, movedX, movedZ), Is.False);

            // The store was generated BEFORE the house was owned: use that same generation mask again.
            var generationHouses = Clone(houses);
            MarkAll(generationHouses, false);
            var baseline = PopulationGenerator.Generate(PopulationTestFixture.Seed, PopulationTestFixture.Settlement(),
                generationHouses, field).Store;
            var json = PopulationDeltaCodec.Save(store, baseline, PopulationTestFixture.Seed,
                PopulationTestFixture.SettlementId, Array.Empty<int>());

            var loadHouses = Clone(houses);
            var generationOwned = PopulationDeltaCodec.ReadGenerationOwned(json);
            MarkAll(loadHouses, false);
            for (var i = 0; i < generationOwned.Length; i++) MarkOwned(loadHouses, generationOwned[i], true);
            var loaded = PopulationGenerator.Generate(PopulationTestFixture.Seed, PopulationTestFixture.Settlement(),
                loadHouses, field).Store;
            var applied = PopulationDeltaCodec.Load(json, loaded);
            loaded.BuildPeopleByCell(field.CellCount);

            Assert.That(applied, Is.GreaterThan(0));
            Assert.That(PopulationDeltaCodec.Compare(store, loaded, out var firstDifference), Is.Zero,
                firstDifference);
            Assert.That(CountHomedAt(loaded, 0), Is.Zero, "the eviction must survive the reload");
            Assert.That(loaded.CountState((int)PersonState.Fled), Is.GreaterThan(0));
            Assert.That(loaded.PersonCount, Is.EqualTo(store.PersonCount));
            Assert.That(loaded.X[0], Is.EqualTo(movedX), "the clamped position must survive save -> load");
            Assert.That(loaded.Z[0], Is.EqualTo(movedZ), "the clamped position must survive save -> load");
            Assert.That(OwnedHouseExclusion.CountInside(loaded, houses, 0), Is.Zero);
        }

        [Test]
        public void UnOwningNeverResurrectsAFamily()
        {
            var houses = PopulationTestFixture.Houses();
            var store = PopulationTestFixture.Generate(houses).Store;
            store.OnHouseOwnershipChanged(houses, 0, true);

            var change = store.OnHouseOwnershipChanged(houses, 0, false);

            Assert.That(change.Applied, Is.True);
            Assert.That(change.MembersEvicted, Is.Zero);
            Assert.That(CountHomedAt(store, 0), Is.Zero, "the initial seed is the only source of households");
            Assert.That(houses[0].OwnedByPlayer, Is.False);
        }

        private static List<HouseRecord> Clone(IReadOnlyList<HouseRecord> houses)
        {
            var copy = new List<HouseRecord>(houses.Count);
            for (var i = 0; i < houses.Count; i++) copy.Add(houses[i]);
            return copy;
        }

        private static void MarkAll(List<HouseRecord> houses, bool owned)
        {
            for (var i = 0; i < houses.Count; i++) MarkOwned(houses, i, owned);
        }

        private static void MarkOwned(List<HouseRecord> houses, int index, bool owned)
        {
            var house = houses[index];
            house.OwnedByPlayer = owned;
            houses[index] = house;
        }

        private static int CountHomedAt(PopulationStore store, int houseIndex)
        {
            var count = 0;
            for (var person = 0; person < store.PersonCount; person++)
                if (store.HomeHouseId[person] == houseIndex) count++;
            return count;
        }

        private static int CountHouseholdsAt(PopulationStore store, int houseIndex)
        {
            var count = 0;
            for (var household = 0; household < store.HouseholdCount; household++)
                if (store.HouseholdHouseId[household] == houseIndex) count++;
            return count;
        }

        private static int HouseholdSizeAt(PopulationStore store, int houseIndex)
        {
            var members = 0;
            for (var household = 0; household < store.HouseholdCount; household++)
                if (store.HouseholdHouseId[household] == houseIndex) members += store.MemberCount[household];
            return members;
        }

        private static int FirstHouseholdAt(PopulationStore store, int houseIndex)
        {
            for (var household = 0; household < store.HouseholdCount; household++)
                if (store.HouseholdHouseId[household] == houseIndex) return household;
            return -1;
        }

        /// <summary>Puts one existing record exactly at a point and keeps its cell index consistent.</summary>
        private static void PlaceInside(PopulationStore store, int person, float x, float z)
        {
            store.X[person] = x;
            store.Z[person] = z;
            if (store.Field != null) store.CellId[person] = store.Field.CellIndexAt(x, z);
        }
    }
}
