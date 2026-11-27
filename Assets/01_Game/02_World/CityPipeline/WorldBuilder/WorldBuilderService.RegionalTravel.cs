using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Queries generated regional access against the current saved site closures.
    public sealed partial class WorldBuilderService
    {
        public IReadOnlyDictionary<ulong, string> CopyRegionalBusStopNames() => StateManager?.CopyRegionalBusStopNames();

        private IEnumerator RestoreRegionalLayout(WorldMapSession session)
        {
            var layout = StateManager?.RegionalLayout;
            if (layout == null)
                yield break;
            var parts = Artifacts.RestoreRegionalLayout(layout);
            var builder = ResolveCityBuilder();
            if (builder == null)
                yield break;
            var context = new WorldBuildContext(session, WorldBuildScope.FullMap(session.WorldBoundsXZ),
                Profile, this, builder, Artifacts, StateManager, null, null, null, null);
            var install = RegionalSiteScene.Install(context, Artifacts.RegionalSites, parts, layout.roads);
            while (install.MoveNext())
                yield return install.Current;
            WorldTileContentGrouping.Build(builder.transform, out _);
        }
        public RegionalJourney PlanRegionalJourney(ulong from, ulong to, int readyMinute,
            IReadOnlyCollection<int> closedRoadIds = null) =>
            Artifacts.RegionalJourneys?.Find(from, to, readyMinute,
                StateManager?.CopyClosedRegionalAccess(), closedRoadIds);

        public static ulong NearestRegionalStop(Vector2 position, IReadOnlyList<PoiState> visible, float radius)
        {
            var nearest = radius * radius;
            var selected = 0UL;
            foreach (var site in visible)
            {
                var distance = (site.positionXZ - position).sqrMagnitude;
                if (distance > nearest || !WorldStateManager.TryReadRegionalId(site.sourceId, out var id))
                    continue;
                if (distance == nearest && selected != 0 && selected < id)
                    continue;
                nearest = distance;
                selected = id;
            }
            return selected;
        }
        public bool CanUseFerry(RegionalFerryTrip trip)
        {
            var blocked = StateManager?.CopyClosedRegionalAccess();
            if (blocked == null)
                return true;
            foreach (var siteId in blocked)
                if (siteId == trip.FromLandingId || siteId == trip.ToLandingId)
                    return false;
            return true;
        }
    }
}
