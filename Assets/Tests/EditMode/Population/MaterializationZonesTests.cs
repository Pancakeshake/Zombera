using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>Materialisation stays inside the zone/vision set, and the tier caps and per-update budget hold.</summary>
    [TestFixture]
    public sealed class MaterializationZonesTests
    {
        [Test]
        public void EveryMaterialisedPersonIsInsideTheZoneOrVisible()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var zones = new MaterializationZones(store, field);

            for (var update = 0; update < 30; update++)
            {
                var time = update * 0.5;
                zones.Update(time, 0f, 0f, 1f, 0f);
                var snapshot = zones.Capture(time, 0f, 0f, 1f, 0f);

                AssertTier(snapshot, store, snapshot.Civilians, 2, MaterializationZones.ZoneExitRadiusMeters);
                AssertTier(snapshot, store, snapshot.Zombies, 2, MaterializationZones.ZoneExitRadiusMeters);
                AssertTier(snapshot, store, snapshot.Proxies, 1, MaterializationZones.VisionRadiusMeters);
            }

            Assert.That(zones.OutOfZoneViolations, Is.Zero);
            Assert.That(zones.MaterializedCount, Is.GreaterThan(0));
        }

        [Test]
        public void CapsAndPerUpdateSpawnBudgetHold()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var zones = new MaterializationZones(store, field);

            for (var update = 0; update < 120; update++)
            {
                zones.Update(update * 0.25, 0f, 0f, 1f, 0f);
                Assert.That(zones.LastSpawnsT2,
                    Is.LessThanOrEqualTo(MaterializationZones.T2SpawnsPerUpdate), "T2 budget at update " + update);
                Assert.That(zones.LastPromotionsT1,
                    Is.LessThanOrEqualTo(MaterializationZones.T1PromotionsPerUpdate),
                    "T1 budget at update " + update);
            }

            Assert.That(zones.MaxT2Civilians, Is.LessThanOrEqualTo(MaterializationZones.T2CivilianCap));
            Assert.That(zones.MaxT2Zombies, Is.LessThanOrEqualTo(MaterializationZones.T2ZombieCap));
            Assert.That(zones.MaxT1, Is.LessThanOrEqualTo(MaterializationZones.T1Cap));
            Assert.That(zones.T2CivilianCount, Is.GreaterThan(0), "the cap test must materialise somebody");
            Assert.That(zones.OutOfZoneViolations, Is.Zero);
        }

        [Test]
        public void ZombieTierAlsoHonoursItsCap()
        {
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            for (var person = 0; person < store.PersonCount; person++)
                store.State[person] = (int)PersonState.Turned;

            var zones = new MaterializationZones(store, field);
            for (var update = 0; update < 80; update++)
            {
                zones.Update(update * 0.25, 0f, 0f, 1f, 0f);
                Assert.That(zones.LastSpawnsT2,
                    Is.LessThanOrEqualTo(MaterializationZones.T2SpawnsPerUpdate));
            }

            Assert.That(zones.MaxT2Zombies, Is.EqualTo(MaterializationZones.T2ZombieCap));
            Assert.That(zones.MaxT2Civilians, Is.Zero);
            Assert.That(zones.OutOfZoneViolations, Is.Zero);
        }

        [Test]
        public void FocusOnAResidentialHouseMaterialisesNearbyCivilians()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var houseIndex = WesternmostResidential(houses);
            Assert.That(houseIndex, Is.GreaterThanOrEqualTo(0), "the fixture must have a residential street");
            var house = houses[houseIndex];

            // Put the records on that street (the live home case): a focus there must not stay at zero just
            // because the house sits away from the settlement centre.
            for (var person = 0; person < store.PersonCount; person++)
            {
                var x = house.X + (person % 5 - 2) * 4f;
                var z = house.Z + (person / 5 % 5 - 2) * 4f;
                store.X[person] = x;
                store.Z[person] = z;
                store.CellId[person] = field.CellIndexAt(x, z);
                store.State[person] = (int)PersonState.Alive;
            }

            store.BuildPeopleByCell(field.CellCount);
            var zones = new MaterializationZones(store, field);
            for (var update = 0; update < 40; update++)
                zones.Update(update * 0.5, house.X, house.Z, 1f, 0f);

            Assert.That(zones.MaxT2Civilians + zones.MaxT1, Is.GreaterThan(0),
                "a focus inside a residential street must materialise at least one civilian");
            Assert.That(zones.OutOfZoneViolations, Is.Zero);
        }

        private static int WesternmostResidential(System.Collections.Generic.List<HouseRecord> houses)
        {
            var best = -1;
            for (var i = 0; i < houses.Count; i++)
            {
                if (!houses[i].Residential) continue;
                if (best < 0 || houses[i].X < houses[best].X) best = i;
            }

            return best;
        }

        private static void AssertTier(ZoneSnapshot snapshot, PopulationStore store, int[] people, int tier,
            float maximumDistance)
        {
            var maximumSquared = maximumDistance * maximumDistance;
            for (var i = 0; i < people.Length; i++)
            {
                var person = people[i];
                var cell = store.CellId[person];
                Assert.That(snapshot.Tiers[cell], Is.EqualTo(tier),
                    "person " + person + " in cell " + cell + " must be tier " + tier);
                var dx = store.X[person];
                var dz = store.Z[person];
                Assert.That(dx * dx + dz * dz, Is.LessThanOrEqualTo(maximumSquared),
                    "person " + person + " materialised beyond the ring");
            }
        }
    }
}
