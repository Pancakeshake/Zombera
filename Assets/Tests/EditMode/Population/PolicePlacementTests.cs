// PolicePlacementTests.cs
// Scope: the deterministic police placement model - station count/rank/farthest-point spread, the candidate
// rules, the officer formula, determinism, the untouched-fields proof, the unchanged delta payload, and the
// police read-model counts. Pure model only, so the offline project links this file unchanged.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class PolicePlacementTests
    {
        private const int Seed = 4242;
        private const string CityId = "police-city";
        private const string CityName = "Police City";

        [Test]
        public void StationCountIsOnePlusOnePerResidentsPerExtraStation()
        {
            Assert.That(PolicePlacement.StationCount(10, 0), Is.EqualTo(1));
            Assert.That(PolicePlacement.StationCount(10, 1499), Is.EqualTo(1));
            Assert.That(PolicePlacement.StationCount(10, 1500), Is.EqualTo(2));
            Assert.That(PolicePlacement.StationCount(10, 2999), Is.EqualTo(2));
            Assert.That(PolicePlacement.StationCount(10, 4500), Is.EqualTo(4));
            Assert.That(PolicePlacement.StationCount(2, 4500), Is.EqualTo(2), "capped at the candidate count");
            Assert.That(PolicePlacement.StationCount(0, 4500), Is.EqualTo(0), "no candidate, no station");
        }

        /// <summary>
        ///     The numbers are asserted, not re-derived, so changing a rounding rule shows up here.
        ///     stations: 0 -> 0; 150 -> 1; 299 -> 1; 1500 -> 2; 4500 -> 4.
        /// </summary>
        [Test]
        public void OfficerFormulaAtTheNamedResidentCheckpoints()
        {
            // residents 0: one station, the per-station minimum only.
            Assert.That(PolicePlacement.OfficerCount(0, 1, 1000), Is.EqualTo(2));
            // residents 150: floor(150 / 150) = 1, below the minimum of 2.
            Assert.That(PolicePlacement.OfficerCount(150, 1, 1000), Is.EqualTo(2));
            // residents 299: floor(299 / 150) = 1, still below the minimum.
            Assert.That(PolicePlacement.OfficerCount(299, 1, 1000), Is.EqualTo(2));
            // residents 1500: 2 stations x 2 = 4, and floor(1500 / 150) = 10 wins.
            Assert.That(PolicePlacement.OfficerCount(1500, 2, 1000), Is.EqualTo(10));
            // residents 4500: 4 stations, floor(4500 / 150) = 30.
            Assert.That(PolicePlacement.OfficerCount(4500, 4, 1000), Is.EqualTo(30));
            // The eligible cap is applied last.
            Assert.That(PolicePlacement.OfficerCount(4500, 4, 7), Is.EqualTo(7));
        }

        [Test]
        public void StationOneIsBestByKindThenDistanceThenId()
        {
            var settlement = Settlement();
            var houses = new List<HouseRecord>
            {
                House("shop-far", HouseKind.Commercial, "Commercial_Shop", 300f, 0f),
                House("core-near", HouseKind.CityCore, "CityCore_Office", 10f, 0f),
                House("industry-near", HouseKind.Industrial, "Industrial_Factory", 20f, 0f),
                House("shop-near", HouseKind.Commercial, "Commercial_Shop", 40f, 0f)
            };
            var stations = new List<int>();

            PolicePlacement.SelectStationHouses(houses, settlement, 1, stations);
            Assert.That(stations.Count, Is.EqualTo(1));
            Assert.That(stations[0], Is.EqualTo(3), "Commercial rank beats the closer CityCore/Industrial");

            PolicePlacement.SelectStationHouses(houses, settlement, 3, stations);
            Assert.That(stations[0], Is.EqualTo(3));
            Assert.That(stations[1], Is.EqualTo(0), "farthest remaining candidate is the far shop");
            Assert.That(stations[2], Is.EqualTo(1), "CityCore outranks Industrial among the leftovers");
        }

        [Test]
        public void LaterStationsAreFarthestPointSamples()
        {
            var settlement = Settlement();
            var houses = new List<HouseRecord>
            {
                House("com-0", HouseKind.Commercial, "Commercial_Shop", 0f, 0f),
                House("com-1", HouseKind.Commercial, "Commercial_Shop", 100f, 0f),
                House("com-2", HouseKind.Commercial, "Commercial_Shop", -100f, 0f),
                House("com-3", HouseKind.Commercial, "Commercial_Shop", 0f, 60f)
            };
            var stations = new List<int>();

            PolicePlacement.SelectStationHouses(houses, settlement, 3, stations);

            // The two 100 m lots tie on distance; the tie is broken by the stable key (position quantised to
            // 0.1 m + archetype), never by the live registration-order id. "-1000..." sorts before "1000...".
            Assert.That(stations, Is.EqualTo(new[] { 0, 2, 1 }),
                "nearest centre first, then the 100 m tie broken by stable key, then the other 100 m point");

            // Renumber the live ids as a different registration order would: the picked station must not move.
            Renumber(houses, "live-");
            var renumbered = new List<int>();
            PolicePlacement.SelectStationHouses(houses, settlement, 3, renumbered);
            Assert.That(renumbered, Is.EqualTo(stations), "the live house id must never decide a station");
        }

        [Test]
        public void HospitalResidentialAndOwnedHousesAreNeverStations()
        {
            var settlement = Settlement();
            var houses = new List<HouseRecord>
            {
                House("residential", HouseKind.Residential, "Residential_House", 0f, 0f),
                House("hospital-kind", HouseKind.Civic, "Hospital_General", 10f, 0f),
                House("hospital-name", HouseKind.Commercial, "Commercial_Hospital_Clinic", 20f, 0f),
                House("owned-shop", HouseKind.Commercial, "Commercial_Shop", 30f, 0f, owned: true),
                House("valid-shop", HouseKind.Commercial, "Commercial_Shop", 40f, 0f)
            };
            var stations = new List<int>();

            PolicePlacement.SelectStationHouses(houses, settlement, 4, stations);

            Assert.That(stations, Is.EqualTo(new[] { 4 }), "only the valid commercial lot is a candidate");
            Assert.That(PolicePlacement.IsCandidate(houses[0], settlement), Is.False);
            Assert.That(PolicePlacement.IsCandidate(houses[1], settlement), Is.False);
            Assert.That(PolicePlacement.IsCandidate(houses[2], settlement), Is.False,
                "a Hospital archetype is excluded even when its kind is Commercial");
            Assert.That(PolicePlacement.IsCandidate(houses[3], settlement), Is.False);
            Assert.That(PolicePlacement.IsCandidate(houses[4], settlement), Is.True);
        }

        [Test]
        public void ZeroCandidateCityIsReportedAndFieldsNoOfficers()
        {
            var settlement = Settlement();
            var houses = ResidentialHouses(8);
            var generation = Generate(Seed, settlement, houses);

            Assert.That(generation.Police.Stations, Is.Zero);
            Assert.That(generation.Police.Officers, Is.Zero);
            Assert.That(CountPolice(generation.Store), Is.Zero);

            var report = new PoliceReport();
            report.Add(generation.Police);
            Assert.That(report.CitiesWithoutStation, Is.EqualTo(new[] { CityName }));
            Assert.That(report.TotalStations, Is.Zero);
            Assert.That(report.TotalOfficers, Is.Zero);
        }

        [Test]
        public void OfficersAreDeterministicAndSeedDependent()
        {
            var settlement = Settlement();
            var houses = DenseCity();
            var first = Generate(Seed, settlement, houses);
            var second = Generate(Seed, settlement, houses);
            var other = Generate(Seed + 1, settlement, houses);

            var firstIds = OfficerIds(first.Store);
            CollectionAssert.AreEqual(firstIds, OfficerIds(second.Store), "same seed must pick the same officers");
            Assert.That(firstIds.Count, Is.GreaterThan(2), "the fixture must field more than the minimum");
            CollectionAssert.AreNotEqual(firstIds, OfficerIds(other.Store), "a different seed must pick a different force");
        }

        [Test]
        public void EveryOfficerWorksAtAStationOfTheirOwnCityAndIsEligible()
        {
            var settlement = Settlement();
            var houses = DenseCity();
            var generation = Generate(Seed, settlement, houses);
            var store = generation.Store;
            var report = generation.Police;
            var officers = 0;

            Assert.That(report.Stations, Is.GreaterThan(0));
            for (var person = 0; person < store.PersonCount; person++)
            {
                if (store.Occupation[person] != (byte)PersonOccupation.Police) continue;
                officers++;
                Assert.That(report.IsStation(store.WorkHouse[person]), Is.True,
                    "officer " + person + " must work at one of its own city's stations");
                var home = store.HomeHouseId[person];
                Assert.That(home >= 0 && home < houses.Count, Is.True);
                Assert.That(houses[home].OwnedByPlayer, Is.False, "no officer lives in a player-owned home");
                Assert.That(store.Barricaded[store.HouseholdId[person]], Is.False,
                    "no officer lives in a barricaded household");
                Assert.That(store.State[person], Is.EqualTo((int)PersonState.Alive));
            }

            Assert.That(officers, Is.EqualTo(report.Officers));
        }

        /// <summary>Hash every field except Occupation and the tagged officers' WorkHouse; seed 1 fixture.</summary>
        [Test]
        public void NonPoliceFieldsAreIdenticalToADisabledRunForSeedOne()
        {
            var settlement = Settlement();
            var houses = DenseCity();
            var enabled = Generate(1, settlement, houses, true);
            var disabled = Generate(1, settlement, houses, false);
            var police = PoliceMask(enabled.Store);

            Assert.That(CountPolice(enabled.Store), Is.GreaterThan(0), "the comparison must not be vacuous");
            Assert.That(CountPolice(disabled.Store), Is.Zero);
            Assert.That(HashNonPolice(disabled.Store, police), Is.EqualTo(HashNonPolice(enabled.Store, police)),
                "adding police must not move any other field");
        }

        /// <summary>The same proof across a three-city fixture, so a per-city stream leak cannot hide.</summary>
        [Test]
        public void NonPoliceFieldsAreIdenticalAcrossThreeCities()
        {
            var total = 0;
            for (var city = 0; city < 3; city++)
            {
                var settlement = Settlement("city-" + city, "City " + city, 400f + city * 100f);
                settlement.CenterX = city * 1000f;
                var houses = CityHouses("city-" + city, city * 1000f, 9);
                var enabled = Generate(1, settlement, houses, true);
                var disabled = Generate(1, settlement, houses, false);
                var police = PoliceMask(enabled.Store);

                Assert.That(CountPolice(enabled.Store), Is.GreaterThan(0), "city " + city + " must field officers");
                Assert.That(HashNonPolice(disabled.Store, police), Is.EqualTo(HashNonPolice(enabled.Store, police)),
                    "city " + city + " must have identical non-police fields");
                total += CountPolice(enabled.Store);
            }

            Assert.That(total, Is.GreaterThan(0));
        }

        [Test]
        public void DeltaPayloadDoesNotEncodeOccupationAndRoundTrips()
        {
            var settlement = Settlement();
            var houses = DenseCity();
            var current = Generate(Seed, settlement, houses).Store;
            var baseline = Generate(Seed, settlement, houses).Store;
            var before = PopulationDeltaCodec.Save(current, baseline, Seed, CityId);
            var bytesBefore = System.Text.Encoding.UTF8.GetByteCount(before);

            // Flip every occupation: the payload must not move a byte.
            for (var person = 0; person < current.PersonCount; person++)
                current.Occupation[person] = current.Occupation[person] == (byte)PersonOccupation.Police
                    ? (byte)PersonOccupation.None
                    : (byte)PersonOccupation.Police;
            var after = PopulationDeltaCodec.Save(current, baseline, Seed, CityId);

            Assert.That(after, Is.EqualTo(before), "the delta payload is independent of Occupation");
            Assert.That(System.Text.Encoding.UTF8.GetByteCount(after), Is.EqualTo(bytesBefore));
            Assert.That(before.IndexOf("occupation", StringComparison.OrdinalIgnoreCase), Is.LessThan(0));
            Assert.That(before.IndexOf("station", StringComparison.OrdinalIgnoreCase), Is.LessThan(0));

            var loaded = Generate(Seed, settlement, houses).Store;
            PopulationDeltaCodec.Load(before, loaded);
            Assert.That(PopulationDeltaCodec.Compare(current, loaded, out var difference), Is.Zero, difference);
        }

        [Test]
        public void PoliceViewCountsFollowStateChanges()
        {
            var settlement = Settlement();
            var generation = Generate(Seed, settlement, DenseCity());
            var store = generation.Store;
            var report = generation.Police;
            var officers = OfficerIndices(store);
            Assert.That(officers.Count, Is.GreaterThanOrEqualTo(2));

            var start = CityPoliceViewBuilder.Build(7, report.Stations, store);
            store.State[officers[0]] = (int)PersonState.Turned;
            store.State[officers[1]] = (int)PersonState.Turned;
            var turned = CityPoliceViewBuilder.Build(7, report.Stations, store);

            Assert.That(turned.CityOrdinal, Is.EqualTo(7));
            Assert.That(turned.Stations, Is.EqualTo(report.Stations));
            Assert.That(turned.Officers, Is.EqualTo(start.Officers));
            Assert.That(turned.OfficersTurned, Is.EqualTo(2));
            Assert.That(turned.OfficersAlive, Is.EqualTo(start.OfficersAlive - 2));

            store.State[officers[2]] = (int)PersonState.Infected;
            store.State[officers[3]] = (int)PersonState.Collapsed;
            store.State[officers[4]] = (int)PersonState.Dead;
            var mixed = CityPoliceViewBuilder.Build(7, report.Stations, store);
            Assert.That(mixed.OfficersInfected, Is.EqualTo(2));
            Assert.That(mixed.OfficersDead, Is.EqualTo(1));
            Assert.That(mixed.OfficersTurned, Is.EqualTo(2));
        }

        [Test]
        public void StationViewResolvesTheStationHouse()
        {
            var settlement = Settlement();
            var houses = DenseCity();
            var report = Generate(Seed, settlement, houses).Police;
            Assert.That(report.Stations, Is.GreaterThan(0));

            Assert.That(PoliceStationViewBuilder.TryBuild(report, houses, 0, out var station), Is.True);
            var house = houses[report.StationHouseIndices[0]];
            Assert.That(station.StationIndex, Is.Zero);
            Assert.That(station.HouseId, Is.EqualTo(house.Id));
            Assert.That(station.X, Is.EqualTo(house.X));
            Assert.That(station.Z, Is.EqualTo(house.Z));
            Assert.That(PoliceStationViewBuilder.TryBuild(report, houses, report.Stations, out _), Is.False);
            Assert.That(PoliceStationViewBuilder.TryBuild(report, houses, -1, out _), Is.False);
        }

        private static SettlementRecord Settlement(string id = CityId, string name = CityName, float half = 600f)
        {
            return new SettlementRecord
            {
                Id = id,
                Name = name,
                Named = true,
                RoadKey = 1,
                CenterX = 0f,
                CenterZ = 0f,
                HalfExtentX = half,
                HalfExtentZ = half
            };
        }

        /// <summary>Renumbers the live ids in place, the way a different registration order would.</summary>
        private static void Renumber(List<HouseRecord> houses, string prefix)
        {
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.Id = prefix + i;
                houses[i] = house;
            }
        }

        private static HouseRecord House(string id, HouseKind kind, string archetype, float x, float z,
            string settlementId = CityId, bool owned = false, int storeys = 2)
        {            return new HouseRecord
            {
                Id = id,
                SettlementId = settlementId,
                Archetype = archetype,
                Kind = kind,
                X = x,
                Z = z,
                DoorX = x,
                DoorZ = z + 5f,
                FootprintX = 20f,
                FootprintZ = 20f,
                Storeys = storeys,
                Registered = true,
                OwnedByPlayer = owned
            };
        }

        private static List<HouseRecord> ResidentialHouses(int count)
        {
            var houses = new List<HouseRecord>(count);
            for (var i = 0; i < count; i++)
                houses.Add(House("res-" + i, HouseKind.Residential, "Residential_House",
                    -100f + i % 8 * 30f, -100f + i / 8 * 30f, CityId, false, 3));
            return houses;
        }

        /// <summary>A city with enough residents to field several officers and 20 station candidates.</summary>
        private static List<HouseRecord> DenseCity()
        {
            var houses = new List<HouseRecord>(170);
            for (var i = 0; i < 150; i++)
                houses.Add(House("res-" + i, HouseKind.Residential, "Residential_House",
                    -300f + i % 12 * 50f, -300f + i / 12 * 50f, CityId, false, 2));
            for (var i = 0; i < 20; i++)
                houses.Add(House("shop-" + i, HouseKind.Commercial, "Commercial_Shop",
                    -250f + i % 5 * 100f, 350f + i / 5 * 40f, CityId, false, 1));
            return houses;
        }

        private static List<HouseRecord> CityHouses(string settlementId, float centerX, int residential)
        {
            var houses = new List<HouseRecord>(residential + 4);
            for (var i = 0; i < residential; i++)
                houses.Add(House("res-" + i, HouseKind.Residential, "Residential_House",
                    centerX - 80f + i % 5 * 30f, -80f + i / 5 * 30f, settlementId, false, 3));
            for (var i = 0; i < 4; i++)
                houses.Add(House("shop-" + i, HouseKind.Commercial, "Commercial_Shop",
                    centerX + 60f + i * 40f, 80f, settlementId, false, 1));
            return houses;
        }

        private static GenerationResult Generate(int seed, SettlementRecord settlement, List<HouseRecord> houses,
            bool policeEnabled = true)
        {
            var options = new PolicePlacementOptions { Enabled = policeEnabled };
            return PopulationGenerator.Generate(seed, settlement, houses, DensityField.Build(settlement), null, 0,
                options);
        }

        private static int CountPolice(PopulationStore store)
        {
            var count = 0;
            for (var person = 0; person < store.PersonCount; person++)
                if (store.Occupation[person] == (byte)PersonOccupation.Police) count++;
            return count;
        }

        private static List<int> OfficerIds(PopulationStore store)
        {
            var ids = new List<int>();
            var officers = OfficerIndices(store);
            for (var i = 0; i < officers.Count; i++) ids.Add(store.PersonId[officers[i]]);
            return ids;
        }

        private static List<int> OfficerIndices(PopulationStore store)
        {
            var indices = new List<int>();
            for (var person = 0; person < store.PersonCount; person++)
                if (store.Occupation[person] == (byte)PersonOccupation.Police) indices.Add(person);
            return indices;
        }

        private static bool[] PoliceMask(PopulationStore store)
        {
            var mask = new bool[store.PersonCount];
            for (var person = 0; person < store.PersonCount; person++)
                mask[person] = store.Occupation[person] == (byte)PersonOccupation.Police;
            return mask;
        }

        /// <summary>
        ///     FNV-1a over every generated field except Occupation and, for the enabled run's officers, WorkHouse
        ///     (the one field police placement is allowed to change).
        /// </summary>
        private static ulong HashNonPolice(PopulationStore store, bool[] policeMask)
        {
            var hash = 1469598103934665603UL;
            Mix(ref hash, store.PersonCount);
            Mix(ref hash, store.HouseholdCount);
            Mix(ref hash, store.CityOrdinal);
            for (var person = 0; person < store.PersonCount; person++)
            {
                Mix(ref hash, store.PersonId[person]);
                Mix(ref hash, store.HouseholdId[person]);
                Mix(ref hash, store.HomeHouseId[person]);
                Mix(ref hash, store.BodyId[person]);
                Mix(ref hash, store.State[person]);
                Mix(ref hash, store.CellId[person]);
                Mix(ref hash, BitConverter.SingleToInt32Bits(store.X[person]));
                Mix(ref hash, BitConverter.SingleToInt32Bits(store.Z[person]));
                Mix(ref hash, BitConverter.SingleToInt32Bits(store.RiseAt[person]));
                Mix(ref hash, store.Flags[person]);
                var isPolice = policeMask != null && person < policeMask.Length && policeMask[person];
                if (!isPolice) Mix(ref hash, store.WorkHouse[person]);
            }

            for (var household = 0; household < store.HouseholdCount; household++)
            {
                Mix(ref hash, store.HouseholdHouseId[household]);
                Mix(ref hash, store.HouseholdCell[household]);
                Mix(ref hash, store.MemberStart[household]);
                Mix(ref hash, store.MemberCount[household]);
                Mix(ref hash, store.SummaryState[household]);
                Mix(ref hash, store.Barricaded[household] ? 1 : 0);
            }

            return hash;
        }

        private static void Mix(ref ulong hash, long value)
        {
            hash ^= (ulong)value;
            hash *= 1099511628211UL;
        }
    }
}
