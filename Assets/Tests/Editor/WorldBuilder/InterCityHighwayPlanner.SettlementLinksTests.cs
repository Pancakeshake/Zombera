using System.Collections.Generic;
using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class InterCityHighwaySettlementLinksTests
    {
        [Test]
        public void VillageBetweenMajorCities_DoesNotCarryTheirHighway()
        {
            var sites = new[]
            {
                Site(CitySiteType.Metropolis, 0), Site(CitySiteType.Village, 900),
                Site(CitySiteType.City, 2000), Site(CitySiteType.SmallTown, 1200)
            };
            var links = BuildLinks(sites);

            Assert.That(links, Is.EqualTo(new[] { (0, 2), (2, 3), (3, 1) }));
        }

        [TestCase(CitySiteType.Metropolis)]
        [TestCase(CitySiteType.Town)]
        public void SmallSettlements_ConnectWithoutAMajorPair(CitySiteType largest)
        {
            var sites = new[] { Site(CitySiteType.Village, 1500), Site(largest, 0), Site(CitySiteType.Village, 1200) };

            Assert.That(BuildLinks(sites), Is.EqualTo(new[] { (1, 2), (2, 0) }));
        }

        private static WorldCitySite Site(CitySiteType type, float x) =>
            new() { SiteType = type, CenterXZ = new Vector2(x, 300f) };

        private static List<(int IndexA, int IndexB)> BuildLinks(WorldCitySite[] sites)
        {
            // The topology only reads managed configuration fields and also runs in the offline harness.
            var settings = (RoadNetworkSettings)FormatterServices.GetUninitializedObject(typeof(RoadNetworkSettings));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(settings, new IntPtr(1));
            settings.highwayMinLinkDistanceMeters = 100f;
            settings.highwayExtraLoopChance = 0.7f;
            return InterCityHighwayPlanner.BuildLinks(sites, settings, 42);
        }
    }
}
