using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Simulation
{
    // Resolves utility outages against the closest saved infrastructure in the region.
    public static partial class RegionalWorldSimulation
    {
        private const float UtilityServiceReach = 3000f;

        [Flags]
        private enum Utility
        {
            None = 0,
            Power = 1,
            Water = 2
        }

        private static void AdvanceUtilities(WorldState state, WorldStateChangeSet changes, long hour)
        {
            var sources = new List<(PoiState Site, Utility Resource)>();
            var consumers = new List<(PoiState Site, Utility Needs)>();
            foreach (var tile in state.tiles)
                CollectUtilitySites(tile.pois, sources, consumers);
            foreach (var item in consumers)
                UpdateUtilitySite(item.Site, item.Needs, sources, changes, hour);
        }

        private static void CollectUtilitySites(IReadOnlyList<PoiState> sites,
            List<(PoiState Site, Utility Resource)> sources, List<(PoiState Site, Utility Needs)> consumers)
        {
            foreach (var site in sites)
            {
                if (site == null || site.regionalAccessRoadId == 0 ||
                    !Enum.TryParse<RegionalSiteKind>(site.archetypeId, out var kind))
                    continue;
                var supplies = SourceUtility(kind);
                if (supplies != Utility.None)
                    sources.Add((site, supplies));
                var needs = RequiredUtilities(kind);
                if (needs != Utility.None)
                    consumers.Add((site, needs));
            }
        }

        private static Utility SourceUtility(RegionalSiteKind kind) => kind switch
        {
            RegionalSiteKind.Substation or RegionalSiteKind.PowerStation => Utility.Power,
            RegionalSiteKind.WaterTower or RegionalSiteKind.PumpStation or RegionalSiteKind.TreatmentPlant => Utility.Water,
            _ => Utility.None
        };

        private static Utility RequiredUtilities(RegionalSiteKind kind) => kind switch
        {
            RegionalSiteKind.FuelStop or RegionalSiteKind.TruckStop or RegionalSiteKind.RestArea or
                RegionalSiteKind.RuralClinic or RegionalSiteKind.EvacuationShelter or RegionalSiteKind.TradingPost
                => Utility.Power | Utility.Water,
            RegionalSiteKind.RadioTower or RegionalSiteKind.Mill or RegionalSiteKind.FreightYard or
                RegionalSiteKind.PumpStation or RegionalSiteKind.TreatmentPlant => Utility.Power,
            RegionalSiteKind.Farmstead or RegionalSiteKind.FireStation or RegionalSiteKind.SurvivorCamp or
                RegionalSiteKind.FactionBase => Utility.Water,
            _ => Utility.None
        };

        private static void UpdateUtilitySite(PoiState site, Utility needs,
            List<(PoiState Site, Utility Resource)> sources, WorldStateChangeSet changes, long hour)
        {
            var outages = Utility.None;
            if ((needs & Utility.Power) != 0 && UtilityInterrupted(site, Utility.Power, sources, hour))
                outages |= Utility.Power;
            if ((needs & Utility.Water) != 0 && UtilityInterrupted(site, Utility.Water, sources, hour))
                outages |= Utility.Water;
            if (site.regionalUtilityOutages == (int)outages)
                return;
            site.regionalUtilityOutages = (int)outages;
            changes?.UpdatedEntityIds.Add(site.id);
        }

        private static bool UtilityInterrupted(PoiState consumer, Utility resource,
            List<(PoiState Site, Utility Resource)> sources, long hour)
        {
            var source = FindUtilitySource(consumer, resource, sources);
            if (source == null)
                return false;
            if (source.depleted || !CanUseAccess(source) || HasScheduledUtilityOutage(source, hour))
                return true;
            if (resource != Utility.Water)
                return false;
            return Enum.TryParse<RegionalSiteKind>(source.archetypeId, out var kind) &&
                   (RequiredUtilities(kind) & Utility.Power) != 0 &&
                   UtilityInterrupted(source, Utility.Power, sources, hour);
        }

        private static bool HasScheduledUtilityOutage(PoiState source, long hour)
        {
            var hash = new StableHash64(0x554C495459UL);
            hash.Append(source.id.value);
            var offset = (long)(hash.Finalize() % 7);
            return (hour / 24 + offset) % 7 == 6;
        }

        private static PoiState FindUtilitySource(PoiState consumer, Utility resource,
            List<(PoiState Site, Utility Resource)> sources)
        {
            PoiState best = null;
            var bestDistance = UtilityServiceReach * UtilityServiceReach;
            foreach (var source in sources)
            {
                if (source.Resource != resource || source.Site == consumer)
                    continue;
                var distance = (source.Site.positionXZ - consumer.positionXZ).sqrMagnitude;
                if (distance > bestDistance || distance == bestDistance && best != null &&
                    string.CompareOrdinal(source.Site.id.value, best.id.value) >= 0)
                    continue;
                best = source.Site;
                bestDistance = distance;
            }
            return best;
        }
    }
}
