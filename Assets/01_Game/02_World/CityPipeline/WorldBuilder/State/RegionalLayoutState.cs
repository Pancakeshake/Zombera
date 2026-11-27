using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    // Saves generated travel and construction separately from mutable POI ownership and stock.
    [Serializable]
    public sealed class RegionalLayoutState
    {
        public List<RoadPolyline> roads = new();
        public List<RegionalLayoutSite> sites = new();
        public List<RegionalLayoutPart> parts = new();
        public List<Vector2> dryJunctions = new();
        public List<RegionalLayoutRailService> railServices = new();

        public static RegionalLayoutState Capture(WorldBuildArtifacts artifacts)
        {
            if (artifacts.RegionalSites == null || artifacts.Roads == null || artifacts.RegionalJourneys == null)
                return null;
            var saved = new RegionalLayoutState
            {
                roads = CopyRoads(UrbanBusStreetPlan.MergeRoads(artifacts.Roads.Roads, artifacts.RegionalJourneyCityStreets)),
                dryJunctions = new List<Vector2>(artifacts.RegionalJourneys.DryJunctions)
            };
            foreach (var site in artifacts.RegionalSites)
                saved.sites.Add(new RegionalLayoutSite(site));
            foreach (var service in artifacts.RegionalRailServices)
                saved.railServices.Add(new RegionalLayoutRailService(service));
            foreach (var part in RegionalSiteConstruction.Plan(artifacts.RegionalSites, artifacts.Landforms, artifacts.RegionalSeaLevel))
                saved.parts.Add(new RegionalLayoutPart(part));
            return saved;
        }

        public RegionalLayoutState Copy()
        {
            var copy = new RegionalLayoutState
            {
                dryJunctions = new List<Vector2>(dryJunctions)
            };
            copy.roads = CopyRoads(roads);
            foreach (var site in sites)
                copy.sites.Add(site.Copy());
            foreach (var part in parts)
                copy.parts.Add(part.Copy());
            if (railServices != null)
                foreach (var service in railServices)
                    copy.railServices.Add(service.Copy());
            return copy;
        }

        internal IReadOnlyList<RegionalRailService> RestoreRailServices()
        {
            var restored = new List<RegionalRailService>();
            if (railServices != null)
                foreach (var service in railServices)
                    if (service?.Restore() is { } valid)
                        restored.Add(valid);
            return restored.AsReadOnly();
        }

        private static List<RoadPolyline> CopyRoads(IReadOnlyList<RoadPolyline> roads)
        {
            var roadsCopy = new List<RoadPolyline>(roads.Count);
            foreach (var road in roads)
                roadsCopy.Add(new RoadPolyline
                {
                    id = road.id,
                    roadClass = road.roadClass,
                    widthMeters = road.widthMeters,
                    isDirtTrack = road.isDirtTrack,
                    pointsXZ = new List<Vector2>(road.pointsXZ)
                });
            return roadsCopy;
        }

        public IReadOnlyList<RegionalSite> RestoreSites()
        {
            var result = new List<RegionalSite>(sites.Count);
            foreach (var site in sites)
                result.Add(site.Restore());
            return result;
        }
    }

    [Serializable]
    public sealed class RegionalLayoutSite
    {
        public string id;
        public RegionalSiteKind kind;
        public Vector2 center;
        public Vector2[] outline;
        public RegionalLayoutAccess[] access;

        public RegionalLayoutSite() { }

        public RegionalLayoutSite(RegionalSite site)
        {
            id = site.Id.ToString("x16");
            kind = site.Kind;
            center = site.CenterXZ;
            outline = new List<Vector2>(site.Outline).ToArray();
            var list = new List<RegionalLayoutAccess>();
            foreach (var route in site.Access)
                list.Add(new RegionalLayoutAccess { kind = route.Kind, roadId = route.RoadId,
                    points = new List<Vector2>(route.PointsXZ).ToArray() });
            access = list.ToArray();
        }

        public RegionalLayoutSite Copy() => new(Restore());
        public RegionalSite Restore()
        {
            var routes = new List<RegionalAccess>(access.Length);
            foreach (var route in access)
                routes.Add(new RegionalAccess(route.kind, route.roadId, (Vector2[])route.points.Clone()));
            return new RegionalSite(Convert.ToUInt64(id, 16), kind, center, (Vector2[])outline.Clone(),
                Array.Empty<RegionalSitePart>(), routes.AsReadOnly());
        }
    }

    [Serializable]
    public sealed class RegionalLayoutAccess
    {
        public string kind;
        public int roadId;
        public Vector2[] points;
    }

    [Serializable]
    public sealed class RegionalLayoutPart
    {
        public string siteId;
        public string kind;
        public string name;
        public Vector3[] vertices;
        public int[] triangles;
        public bool collidable;

        public RegionalLayoutPart() { }

        public RegionalLayoutPart(RegionalBuiltPart part)
        {
            siteId = part.SiteId.ToString("x16");
            kind = part.Kind;
            name = part.Name;
            vertices = (Vector3[])part.Vertices.Clone();
            triangles = (int[])part.Triangles.Clone();
            collidable = part.Collidable;
        }

        public RegionalLayoutPart Copy() => new(Restore());
        public RegionalBuiltPart Restore() => new(Convert.ToUInt64(siteId, 16), kind, name,
            vertices, triangles, collidable);
    }
}
