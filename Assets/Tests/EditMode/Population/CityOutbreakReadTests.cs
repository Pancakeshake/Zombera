// CityOutbreakReadTests.cs
// Scope: the per-city read API's model half - the state histogram and Collapse01 - and the ordinal lookup that
// maps a world XZ to a city. Pure model only, so the offline project links this file unchanged.

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class CityOutbreakReadTests
    {
        private const int Ordinal = 7;
        private const string CityId = "city-7";
        private const string CityName = "City Seven";

        [Test]
        public void CountsMatchTheStore()
        {
            var store = GenerateStore();

            // One record of every state, so the field-to-state mapping cannot pass on an all-alive city.
            store.State[0] = (int)PersonState.Infected;
            store.State[1] = (int)PersonState.Collapsed;
            store.State[2] = (int)PersonState.Turned;
            store.State[3] = (int)PersonState.Dead;
            store.State[4] = (int)PersonState.Fled;
            store.State[5] = (int)PersonState.Sheltering;
            store.State[6] = (int)PersonState.Alive;

            var view = Build(store);

            Assert.That(view.CityOrdinal, Is.EqualTo(Ordinal));
            Assert.That(view.CityId, Is.EqualTo(CityId));
            Assert.That(view.CityName, Is.EqualTo(CityName));
            Assert.That(view.Total, Is.EqualTo(store.PersonCount));
            Assert.That(view.Alive, Is.EqualTo(store.CountState((int)PersonState.Alive)));
            Assert.That(view.Infected, Is.EqualTo(store.CountState((int)PersonState.Infected)));
            Assert.That(view.Collapsed, Is.EqualTo(store.CountState((int)PersonState.Collapsed)));
            Assert.That(view.Turned, Is.EqualTo(store.CountState((int)PersonState.Turned)));
            Assert.That(view.Dead, Is.EqualTo(store.CountState((int)PersonState.Dead)));
            Assert.That(view.Fled, Is.EqualTo(store.CountState((int)PersonState.Fled)));
            Assert.That(view.Sheltering, Is.EqualTo(store.CountState((int)PersonState.Sheltering)));
            Assert.That(Sum(view), Is.EqualTo(view.Total), "the histogram must account for every record");
        }

        [Test]
        public void Collapse01IsZeroForAFreshCity()
        {
            var store = GenerateStore();
            var view = Build(store);

            Assert.That(view.Alive + view.Sheltering, Is.EqualTo(view.Total));
            Assert.That(view.Collapse01, Is.Zero);
        }

        [Test]
        public void Collapse01RisesWithTurnedAndDead()
        {
            var store = GenerateStore();
            var counts = new int[CityOutbreakViewBuilder.CountsLength];
            var start = CityOutbreakViewBuilder.Build(Ordinal, CityId, CityName, store, counts);
            var quarter = store.PersonCount / 4;

            for (var i = 0; i < quarter; i++) store.State[i] = (int)PersonState.Turned;
            var turned = CityOutbreakViewBuilder.Build(Ordinal, CityId, CityName, store, counts);
            Assert.That(turned.Turned, Is.EqualTo(quarter));
            Assert.That(turned.Collapse01, Is.GreaterThan(start.Collapse01));
            Assert.That(turned.Collapse01,
                Is.EqualTo(1f - (turned.Alive + turned.Sheltering) / (float)turned.Total).Within(1e-6f));

            for (var i = quarter; i < quarter * 2; i++) store.State[i] = (int)PersonState.Dead;
            var dead = CityOutbreakViewBuilder.Build(Ordinal, CityId, CityName, store, counts);
            Assert.That(dead.Dead, Is.EqualTo(quarter));
            Assert.That(dead.Collapse01, Is.GreaterThan(turned.Collapse01));

            for (var i = 0; i < store.PersonCount; i++) store.State[i] = (int)PersonState.Dead;
            Assert.That(Build(store).Collapse01, Is.EqualTo(1f), "nobody alive or sheltering means total collapse");
        }

        [Test]
        public void Collapse01IsZeroForAnEmptyCity()
        {
            var store = new PopulationStore();
            var counts = new int[CityOutbreakViewBuilder.CountsLength];
            var view = CityOutbreakViewBuilder.Build(0, "empty", "Empty City", store, counts);

            Assert.That(view.Total, Is.Zero);
            Assert.That(view.Collapse01, Is.Zero);
            Assert.That(Sum(view), Is.Zero);
        }

        [Test]
        public void OrdinalLookupFindsEachCityCentre()
        {
            var regions = TwoCities();

            Assert.That(CityOutbreakLookup.TryFindNearest(regions, 0f, 0f, out var first), Is.True);
            Assert.That(first, Is.Zero);
            Assert.That(CityOutbreakLookup.TryFindNearest(regions, 400f, 5f, out var second), Is.True);
            Assert.That(second, Is.EqualTo(1));
        }

        [Test]
        public void OrdinalLookupReachesThePaddingBandButNotPastIt()
        {
            var regions = TwoCities();
            var edge = 100f + PopulationCityAssembler.SettlementEdgePaddingMeters;
            Assert.That(edge, Is.EqualTo(125f), "the assembler's documented 25 m padding");

            Assert.That(CityOutbreakLookup.TryFindNearest(regions, edge - 0.01f, 60f, out var inside), Is.True);
            Assert.That(inside, Is.Zero, "10 m past the rectangle is still inside the padded city");
            Assert.That(CityOutbreakLookup.TryFindNearest(regions, edge + 0.01f, 60f, out var outside), Is.False);
            Assert.That(outside, Is.EqualTo(-1));
        }

        [Test]
        public void OrdinalLookupPrefersTheNearestCentreWhereRectanglesOverlap()
        {
            var regions = new List<CityOutbreakRegion>
            {
                new CityOutbreakRegion(0, Settlement("city-0", 0f, 0f, 60f, 60f)),
                new CityOutbreakRegion(1, Settlement("city-1", 100f, 0f, 60f, 60f))
            };

            // The padded rectangles overlap from x = 15 to x = 85.
            Assert.That(CityOutbreakLookup.TryFindNearest(regions, 40f, 0f, out var nearFirst), Is.True);
            Assert.That(nearFirst, Is.Zero);
            Assert.That(CityOutbreakLookup.TryFindNearest(regions, 60f, 0f, out var nearSecond), Is.True);
            Assert.That(nearSecond, Is.EqualTo(1));
        }

        [Test]
        public void OrdinalLookupIsFalseOutsideEveryCity()
        {
            Assert.That(CityOutbreakLookup.TryFindNearest(TwoCities(), 1000f, 1000f, out var ordinal), Is.False);
            Assert.That(ordinal, Is.EqualTo(-1));
            Assert.That(CityOutbreakLookup.TryFindNearest(new List<CityOutbreakRegion>(), 0f, 0f, out ordinal),
                Is.False);
            Assert.That(ordinal, Is.EqualTo(-1));
        }

        /// <summary>Control: the assembler and the lookup must call the same band "this city".</summary>
        [Test]
        public void AssemblerAndLookupAgreeOnThePaddingBand()
        {
            var settlements = new List<SettlementRecord> { Settlement("solo", 0f, 0f, 50f, 50f) };
            var houses = new List<HouseRecord>
            {
                new HouseRecord
                {
                    Id = "house-edge",
                    Archetype = "Residential_House",
                    Kind = HouseKind.Residential,
                    X = 70f,
                    Z = 0f,
                    DoorX = 70f,
                    FootprintX = 12f,
                    FootprintZ = 10f,
                    Storeys = 1
                }
            };

            var strays = PopulationCityAssembler.Assign(settlements, houses, null);

            Assert.That(houses[0].SettlementId, Is.EqualTo("solo"), "20 m past the rectangle is inside the 25 m band");
            Assert.That(strays.Count, Is.Zero);
            var regions = new List<CityOutbreakRegion> { new CityOutbreakRegion(3, settlements[0]) };
            Assert.That(CityOutbreakLookup.TryFindNearest(regions, houses[0].X, houses[0].Z, out var ordinal), Is.True);
            Assert.That(ordinal, Is.EqualTo(3));
        }

        private static int Sum(in CityOutbreakView view)
        {
            return view.Alive + view.Infected + view.Collapsed + view.Turned + view.Dead + view.Fled + view.Sheltering;
        }

        private static PopulationStore GenerateStore()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            Assert.That(store.PersonCount, Is.GreaterThan(8), "the fixture must hold at least one record per state");
            return store;
        }

        private static CityOutbreakView Build(PopulationStore store)
        {
            var counts = new int[CityOutbreakViewBuilder.CountsLength];
            return CityOutbreakViewBuilder.Build(Ordinal, CityId, CityName, store, counts);
        }

        private static SettlementRecord Settlement(string id, float x, float z, float halfExtentX, float halfExtentZ)
        {
            return new SettlementRecord
            {
                Id = id,
                Name = id,
                Named = true,
                RoadKey = -1,
                CenterX = x,
                CenterZ = z,
                HalfExtentX = halfExtentX,
                HalfExtentZ = halfExtentZ
            };
        }

        private static List<CityOutbreakRegion> TwoCities()
        {
            return new List<CityOutbreakRegion>
            {
                new CityOutbreakRegion(0, Settlement("city-0", 0f, 0f, 100f, 100f)),
                new CityOutbreakRegion(1, Settlement("city-1", 400f, 0f, 100f, 100f))
            };
        }
    }
}
