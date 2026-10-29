using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     Houses join a named site's rectangle padded by <see cref="PopulationCityAssembler.SettlementEdgePaddingMeters" />
    ///     (nearest centre breaking a tie); a house outside every padded rectangle attaches to the nearest site
    ///     within <see cref="PopulationCityAssemblerOptions.DefaultStrayAttachMaxMeters" />, and only houses past
    ///     that limit are grouped by a 150 m single-link chain. A cluster centred inside a settlement's padding
    ///     merges back into it.
    /// </summary>
    [TestFixture]
    public sealed class PopulationCityAssemblerTests
    {
        [Test]
        public void HousesAtTheMeasuredEdgeOffsetsJoinTheRectInsteadOfSplittingOff()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Deadspring", 0f, 0f) };
            var houses = new List<HouseRecord>
            {
                House("edge-0.5", "", 50.5f, 0f),
                House("edge-1.6", "", 0f, 51.6f),
                House("edge-6.0", "", 56f, 0f),
                House("edge-7.4", "", 0f, 57.4f)
            };

            PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(1), "the live edge rows must not become their own city");
            for (var i = 0; i < houses.Count; i++)
                Assert.That(houses[i].SettlementId, Is.EqualTo("site-0"), houses[i].Id);
        }

        [Test]
        public void HousesAt30And60And99MetersOutsideTheRectAttach()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Deadspring", 0f, 0f) };
            var houses = new List<HouseRecord>
            {
                House("inside", "", 0f, 0f),
                House("edge-30", "", 80f, 0f),
                House("edge-60", "", 110f, 0f),
                House("edge-99", "", 149f, 0f)
            };

            var strays = PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(1), "every house is within the 100 m stray limit");
            for (var i = 0; i < houses.Count; i++)
                Assert.That(houses[i].SettlementId, Is.EqualTo("site-0"), houses[i].Id);
            Assert.That(strays.Count, Is.EqualTo(0));
            Assert.That(strays.AttachMaxMeters, Is.EqualTo(100f));
        }

        [Test]
        public void HousesAt101MetersStillClusterAndAreReportedAsStrays()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Deadspring", 0f, 0f) };
            var houses = new List<HouseRecord>
            {
                House("inside", "", 0f, 0f),
                House("far-a", "", 151f, 0f),
                House("far-b", "", 180f, 0f)
            };

            var strays = PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(2));
            Assert.That(houses[1].SettlementId, Does.StartWith("spatial-"), "101 m is past the 100 m limit");
            Assert.That(houses[2].SettlementId, Is.EqualTo(houses[1].SettlementId), "strays still cluster");
            Assert.That(strays.Count, Is.EqualTo(2));
            Assert.That(strays.MaxDistanceMeters, Is.EqualTo(130f).Within(0.001f));
            for (var i = 0; i < strays.Count; i++)
            {
                Assert.That(strays.Houses[i].Id, Is.EqualTo(i == 0 ? "far-a" : "far-b"));
                Assert.That(strays.Houses[i].NearestSiteId, Is.EqualTo("site-0"));
            }

            Assert.That(strays.Houses[0].DistanceMeters, Is.EqualTo(101f).Within(0.001f));
        }

        [Test]
        public void AStrayTieGoesToTheNearerCentre()
        {
            var settlements = new List<SettlementRecord>
            {
                Site("site-a", "A", 0f, 0f),
                Site("site-b", "B", 20f, 0f, 30f)
            };
            var houses = new List<HouseRecord> { House("h", "", 80f, 0f) };

            var strays = PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(strays.Count, Is.EqualTo(0));
            Assert.That(houses[0].SettlementId, Is.EqualTo("site-b"),
                "both rect edges are 30 m away, but B's centre is nearer");
        }

        [Test]
        public void AConfiguredLimitOfZeroDisablesAttachment()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Deadspring", 0f, 0f) };
            var houses = new List<HouseRecord> { House("inside", "", 0f, 0f), House("edge-30", "", 80f, 0f) };
            var options = new PopulationCityAssemblerOptions { StrayAttachMaxMeters = 0f };

            var strays = PopulationCityAssembler.Assign(settlements, houses, options);

            Assert.That(settlements.Count, Is.EqualTo(2));
            Assert.That(houses[1].SettlementId, Does.StartWith("spatial-"));
            Assert.That(strays.Count, Is.EqualTo(1));
            Assert.That(strays.AttachMaxMeters, Is.EqualTo(0f));
        }

        [Test]
        public void AHouseBeyondThePaddingStillMakesItsOwnCity()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Deadspring", 0f, 0f) };
            var houses = new List<HouseRecord> { House("inside", "", 0f, 0f), House("far", "", 176f, 0f) };

            var strays = PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(2));
            Assert.That(houses[0].SettlementId, Is.EqualTo("site-0"));
            Assert.That(strays.Count, Is.EqualTo(1), "126 m out is past the 100 m attach limit");
            Assert.That(houses[1].SettlementId, Does.StartWith("spatial-"));
        }

        [Test]
        public void OverlappingPaddedRectsChooseTheNearestCentre()
        {
            var settlements = new List<SettlementRecord>
            {
                Site("site-a", "A", 0f, 0f),
                Site("site-b", "B", 60f, 0f)
            };
            var houses = new List<HouseRecord> { House("h", "", 40f, 0f) };

            PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(2), "both sites are kept, with or without houses");
            Assert.That(houses[0].SettlementId, Is.EqualTo("site-b"), "40 m from A, 20 m from B");
        }

        [Test]
        public void AClusterCentredInsideThePaddingMergesIntoTheSettlement()
        {
            var settlements = new List<SettlementRecord>
            {
                new()
                {
                    Id = "site-0",
                    Name = "Hamlet",
                    Named = true,
                    RoadKey = -1,
                    CenterX = 0f,
                    CenterZ = 0f,
                    HalfExtentX = 10f,
                    HalfExtentZ = 10f
                }
            };
            var houses = new List<HouseRecord>();
            for (var i = 0; i < 8; i++)
            {
                var angle = i * (MathF.PI / 4f);
                houses.Add(House("ring-" + i, "", MathF.Cos(angle) * 155f, MathF.Sin(angle) * 155f));
            }

            var strays = PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(1),
                "each house is more than 140 m out (past the 100 m limit), but the ring's centroid is the site centre");
            for (var i = 0; i < houses.Count; i++)
                Assert.That(houses[i].SettlementId, Is.EqualTo("site-0"));
            Assert.That(strays.Count, Is.EqualTo(8), "all eight were past the limit before the merge");
        }
        [Test]
        public void NamedSitesKeepTheirHousesAndTheRestCluster()
        {
            var settlements = new List<SettlementRecord>
            {
                Site("site-0", "Deadspring", 0f, 0f),
                Site("site-1", "Blackspring", 2000f, 0f)
            };
            var houses = new List<HouseRecord>
            {
                House("named-a", "site-0", 10f, 0f),
                House("named-b", "site-0", 40f, 0f),
                House("free-a", "", 1000f, 0f),
                House("free-b", "", 1120f, 0f),
                House("free-c", "", 3000f, 0f),
                House("free-d", "", 3060f, 0f)
            };

            PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(4));
            Assert.That(settlements[0].Id, Is.EqualTo("site-0"));
            Assert.That(settlements[1].Id, Is.EqualTo("site-1"), "named sites keep their input order");
            Assert.That(houses[0].SettlementId, Is.EqualTo("site-0"));
            Assert.That(houses[1].SettlementId, Is.EqualTo("site-0"));
            Assert.That(houses[2].SettlementId, Is.EqualTo(houses[3].SettlementId));
            Assert.That(houses[4].SettlementId, Is.EqualTo(houses[5].SettlementId));
            Assert.That(houses[2].SettlementId, Is.Not.EqualTo(houses[4].SettlementId));

            for (var i = 0; i < houses.Count; i++)
                Assert.That(houses[i].SettlementId, Is.Not.Null.And.Not.Empty, "house " + houses[i].Id);
        }

        [Test]
        public void AChainInside150mJoinsButAGapBeyondItSplits()
        {
            var settlements = new List<SettlementRecord>();
            var houses = new List<HouseRecord>
            {
                House("a", "", 0f, 0f),
                House("b", "", 140f, 0f),
                House("c", "", 280f, 0f),
                House("far", "", 500f, 0f)
            };

            PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(2));
            Assert.That(houses[0].SettlementId, Is.EqualTo(houses[1].SettlementId));
            Assert.That(houses[1].SettlementId, Is.EqualTo(houses[2].SettlementId), "single-link chain");
            Assert.That(houses[3].SettlementId, Is.Not.EqualTo(houses[2].SettlementId), "220 m gap splits");
        }

        [Test]
        public void CentreIsTheHouseWeightedCentroidAndBoundsComeFromTheBox()
        {
            var settlements = new List<SettlementRecord> { Site("site-0", "Centre", 40f, 10f) };
            var houses = new List<HouseRecord>
            {
                House("a", "site-0", 10f, 20f),
                House("b", "site-0", 30f, 0f)
            };

            PopulationCityAssembler.Assign(settlements, houses);

            Assert.That(settlements.Count, Is.EqualTo(1));
            Assert.That(settlements[0].CenterX, Is.EqualTo(20f).Within(0.001f));
            Assert.That(settlements[0].CenterZ, Is.EqualTo(10f).Within(0.001f));
            Assert.That(settlements[0].HalfExtentX,
                Is.EqualTo(PopulationCityAssembler.MinimumHalfExtentMeters).Within(0.001f));
            Assert.That(settlements[0].HalfExtentZ,
                Is.EqualTo(PopulationCityAssembler.MinimumHalfExtentMeters).Within(0.001f));
        }

        [Test]
        public void SameInputGivesTheSameCities()
        {
            var first = BuildOrderingInput();
            var second = BuildOrderingInput();
            PopulationCityAssembler.Assign(first.Settlements, first.Houses);
            PopulationCityAssembler.Assign(second.Settlements, second.Houses);

            Assert.That(second.Settlements.Count, Is.EqualTo(first.Settlements.Count));
            for (var i = 0; i < first.Settlements.Count; i++)
            {
                Assert.That(second.Settlements[i].Id, Is.EqualTo(first.Settlements[i].Id), "city " + i);
                Assert.That(second.Settlements[i].CenterX, Is.EqualTo(first.Settlements[i].CenterX));
                Assert.That(second.Settlements[i].HalfExtentZ,
                    Is.EqualTo(first.Settlements[i].HalfExtentZ));
            }

            for (var i = 0; i < first.Houses.Count; i++)
                Assert.That(second.Houses[i].SettlementId, Is.EqualTo(first.Houses[i].SettlementId));
        }

        [Test]
        public void HouseInputOrderDoesNotChangeCityIds()
        {
            var first = BuildOrderingInput();
            var second = BuildOrderingInput();
            second.Houses.Reverse();
            PopulationCityAssembler.Assign(first.Settlements, first.Houses);
            PopulationCityAssembler.Assign(second.Settlements, second.Houses);

            Assert.That(second.Settlements.Count, Is.EqualTo(first.Settlements.Count));
            for (var i = 0; i < first.Settlements.Count; i++)
                Assert.That(second.Settlements[i].Id, Is.EqualTo(first.Settlements[i].Id), "city " + i);

            for (var i = 0; i < first.Houses.Count; i++)
            {
                var expected = FindCity(first.Houses, first.Houses[i].Id);
                var actual = FindCity(second.Houses, second.Houses[i].Id);
                Assert.That(actual, Is.EqualTo(expected), "house " + second.Houses[i].Id +
                    " must keep its city when the scan order changes");
            }
        }

        private static string FindCity(List<HouseRecord> houses, string id)
        {
            for (var i = 0; i < houses.Count; i++)
                if (houses[i].Id == id) return houses[i].SettlementId;
            return null;
        }

        private static (List<SettlementRecord> Settlements, List<HouseRecord> Houses) BuildOrderingInput()
        {
            var settlements = new List<SettlementRecord> { Site("site-1", "One", 0f, 0f) };
            var houses = new List<HouseRecord>
            {
                House("n", "site-1", 0f, 0f),
                House("a1", "", 1200f, 0f),
                House("a2", "", 1300f, 0f),
                House("a3", "", 1400f, 0f),
                House("b1", "", 2600f, 0f),
                House("b2", "", 2700f, 0f)
            };
            return (settlements, houses);
        }

        private static SettlementRecord Site(string id, string name, float x, float z, float halfExtentX = 50f,
            float halfExtentZ = 50f)
        {
            return new SettlementRecord
            {
                Id = id,
                Name = name,
                Named = true,
                RoadKey = -1,
                CenterX = x,
                CenterZ = z,
                HalfExtentX = halfExtentX,
                HalfExtentZ = halfExtentZ
            };
        }

        private static HouseRecord House(string id, string settlementId, float x, float z)
        {
            return new HouseRecord
            {
                Id = id,
                SettlementId = settlementId,
                Archetype = "Residential_House",
                Kind = HouseKind.Residential,
                X = x,
                Z = z,
                FootprintX = 10f,
                FootprintZ = 8f,
                Storeys = 1,
                Registered = true
            };
        }
    }
}
