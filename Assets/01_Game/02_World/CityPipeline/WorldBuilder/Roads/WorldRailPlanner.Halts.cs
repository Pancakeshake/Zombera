// WorldRailPlanner.Halts — adds a halt for each town the routed track already passes.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRailPlanner
    {
        private const float HaltSiteReachMeters = 250f;      // the track must pass within the site rect grown by this
        private const float HaltCandidateMaxOffsetMeters = 40f; // a street-frontage candidate's TrackXZ must be this close to the track
        private const float HaltStructureClearMeters = 60f;  // no halt on or near a bridge / road overpass deck
        private const int HaltPlaceholderClearPoints = 8;    // no halt within this many centerline points of a tunnel/viaduct
        private const float HaltLinkEndClearMeters = 400f;   // keep halts away from the link's end stations (arc length)

        private static WorldRailPlan AddHalts(WorldRailPlan plan, WorldSitePlan sites, LandformField field,
            HydrologyPlan hydrology, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<RoadPolyline> cityRoads)
        {
            if (plan == null || sites == null || field == null || hydrology == null || roads == null || plan.Links.Count == 0)
                return plan;

            var allRoads = roads;
            if (cityRoads is { Count: > 0 })
            {
                var merged = new List<RoadPolyline>(roads);
                merged.AddRange(cityRoads);
                allRoads = merged;
            }

            var stations = new List<WorldRailStation>(plan.Stations);
            var links = new List<WorldRailLink>(plan.Links);
            var scoreField = StationScoringField(field);
            var towns = new List<WorldCitySite>();
            foreach (var site in sites.CitySites)
                if (site != null && (site.SiteType == CitySiteType.Town || site.SiteType == CitySiteType.SmallTown))
                    towns.Add(site);
            towns.Sort((a, b) => a.StableId.CompareTo(b.StableId));

            foreach (var site in towns)
            {
                if (HasStation(stations, site.StableId) || !TrackPassesSite(links, site))
                    continue;
                var candidates = FindStationCandidates(site, field, scoreField, hydrology, allRoads);
                // Chain-time towns have no streets yet, so no frontage candidate: fall back to the track point nearest the town.
                if (!TryPickHalt(links, candidates, out var li, out var k, out var candidate)
                    && !TryPickTrackSideHalt(links, site.CenterXZ, out li, out k))
                    continue;
                var p = links[li].Centerline[k];
                var tangent = new Vector2(links[li].Centerline[k + 1].x - links[li].Centerline[k - 1].x,
                    links[li].Centerline[k + 1].z - links[li].Centerline[k - 1].z);
                tangent.Normalize();
                var track = new Vector2(p.x, p.z);
                var (center, frontage) = candidate != null
                    ? (candidate.CenterXZ, candidate.FrontageXZ)
                    : TrackSideFrontage(track, tangent, site.CenterXZ);
                if (!WithinHaltReach(site, center))
                    continue;
                stations.Add(new WorldRailStation(site.StableId, site.DisplayName, track,
                    center, frontage, tangent, p.y));
                var split = SplitLinkAt(links[li], k, site.StableId);
                links[li] = split.First;
                links.Insert(li + 1, split.Second);
                Console.WriteLine("[W11] rail halt " + site.DisplayName + " link " + li + " point " + k);
            }

            return new WorldRailPlan(stations, links, plan.Omissions, plan.IsInterchangePlan);
        }

        private static bool HasStation(List<WorldRailStation> stations, ulong siteId)
        {
            foreach (var station in stations)
                if (station.SiteId == siteId)
                    return true;
            return false;
        }

        private static bool TrackPassesSite(List<WorldRailLink> links, WorldCitySite site)
        {
            var half = new Vector2(site.HalfWidthMeters, site.HalfDepthMeters);
            var area = new Rect(site.CenterXZ - half - Vector2.one * HaltSiteReachMeters,
                (half + Vector2.one * HaltSiteReachMeters) * 2f);
            foreach (var link in links)
                foreach (var point in link.Centerline)
                    if (area.Contains(new Vector2(point.x, point.z)))
                        return true;
            return false;
        }

        private static bool TryPickHalt(List<WorldRailLink> links, List<WorldRailStation> candidates,
            out int linkIndex, out int pointIndex, out WorldRailStation candidate)
        {
            linkIndex = -1;
            pointIndex = -1;
            candidate = null;
            var best = HaltCandidateMaxOffsetMeters * HaltCandidateMaxOffsetMeters;
            foreach (var option in candidates)
                for (var li = 0; li < links.Count; li++)
                {
                    if (!TryFindSplitPoint(links[li], option.TrackXZ, out var k, out var distance) || distance >= best)
                        continue;
                    best = distance;
                    linkIndex = li;
                    pointIndex = k;
                    candidate = option;
                }
            return candidate != null;
        }

        // Matches the w11 gate: a halt centre may sit up to HaltSiteReachMeters outside the town rect on each axis.
        private static bool WithinHaltReach(WorldCitySite site, Vector2 center)
        {
            return Mathf.Abs(center.x - site.CenterXZ.x) <= site.HalfWidthMeters + HaltSiteReachMeters
                && Mathf.Abs(center.y - site.CenterXZ.y) <= site.HalfDepthMeters + HaltSiteReachMeters;
        }

        private static bool TryPickTrackSideHalt(List<WorldRailLink> links, Vector2 siteCenter, out int linkIndex, out int pointIndex)
        {
            linkIndex = -1;
            pointIndex = -1;
            var best = float.PositiveInfinity;
            for (var li = 0; li < links.Count; li++)
            {
                if (!TryFindSplitPoint(links[li], siteCenter, out var k, out var distance) || distance >= best)
                    continue;
                best = distance;
                linkIndex = li;
                pointIndex = k;
            }
            return linkIndex >= 0;
        }

        // Same offsets as planned stations: centre 13 m and frontage 28 m off the track, on the town side.
        private static (Vector2 Center, Vector2 Frontage) TrackSideFrontage(Vector2 track, Vector2 tangent, Vector2 siteCenter)
        {
            var normal = new Vector2(-tangent.y, tangent.x);
            if (Vector2.Dot(siteCenter - track, normal) < 0f)
                normal = -normal;
            return (track + normal * StationToTrackOffset, track + normal * 28f);
        }

        private static bool TryFindSplitPoint(WorldRailLink link, Vector2 trackXZ, out int pointIndex, out float distance)
        {
            pointIndex = -1;
            distance = float.PositiveInfinity;
            var centerline = link.Centerline;
            if (centerline.Count < 3)
                return false;
            var total = CenterlineLength(centerline);
            var along = 0f;
            for (var i = 1; i < centerline.Count - 1; i++)
            {
                along += Vector3.Distance(centerline[i - 1], centerline[i]);
                if (along < HaltLinkEndClearMeters || total - along < HaltLinkEndClearMeters)
                    continue;
                var point = new Vector2(centerline[i].x, centerline[i].z);
                if (NearStructure(link, point) || NearPlaceholder(link, i))
                    continue;
                var d = (point - trackXZ).sqrMagnitude;
                if (d >= distance)
                    continue;
                distance = d;
                pointIndex = i;
            }
            return pointIndex >= 0;
        }

        private static float CenterlineLength(IReadOnlyList<Vector3> centerline)
        {
            var total = 0f;
            for (var i = 1; i < centerline.Count; i++)
                total += Vector3.Distance(centerline[i - 1], centerline[i]);
            return total;
        }

        private static bool NearStructure(WorldRailLink link, Vector2 point)
        {
            var limit = HaltStructureClearMeters * HaltStructureClearMeters;
            foreach (var deck in link.Bridges)
                if (DistanceSq(point, deck.StartXZ, deck.EndXZ) <= limit)
                    return true;
            foreach (var deck in link.RoadOverpasses)
                if (DistanceSq(point, deck.StartXZ, deck.EndXZ) <= limit)
                    return true;
            return false;
        }

        private static bool NearPlaceholder(WorldRailLink link, int index)
        {
            foreach (var placeholder in link.Tunnels)
                if (index >= placeholder.FirstPoint - HaltPlaceholderClearPoints &&
                    index <= placeholder.LastPoint + HaltPlaceholderClearPoints)
                    return true;
            foreach (var placeholder in link.Viaducts)
                if (index >= placeholder.FirstPoint - HaltPlaceholderClearPoints &&
                    index <= placeholder.LastPoint + HaltPlaceholderClearPoints)
                    return true;
            return false;
        }

        private static (WorldRailLink First, WorldRailLink Second) SplitLinkAt(WorldRailLink link, int k, ulong haltId)
        {
            var centerline = link.Centerline;
            var firstLine = new List<Vector3>(k + 1);
            for (var i = 0; i <= k; i++)
                firstLine.Add(centerline[i]);
            var secondLine = new List<Vector3>(centerline.Count - k);
            for (var i = k; i < centerline.Count; i++)
                secondLine.Add(centerline[i]);

            var firstBridges = new List<WorldRailBridge>();
            var secondBridges = new List<WorldRailBridge>();
            SplitBridges(link.Bridges, centerline, k, firstBridges, secondBridges);
            var firstOverpasses = new List<WorldRailBridge>();
            var secondOverpasses = new List<WorldRailBridge>();
            SplitBridges(link.RoadOverpasses, centerline, k, firstOverpasses, secondOverpasses);

            var firstTunnels = new List<WorldRailPlaceholder>();
            var secondTunnels = new List<WorldRailPlaceholder>();
            SplitPlaceholders(link.Tunnels, k, firstTunnels, secondTunnels);
            var firstViaducts = new List<WorldRailPlaceholder>();
            var secondViaducts = new List<WorldRailPlaceholder>();
            SplitPlaceholders(link.Viaducts, k, firstViaducts, secondViaducts);

            return (new WorldRailLink(link.FromSiteId, haltId, firstLine, firstBridges, firstOverpasses,
                    firstTunnels, firstViaducts),
                new WorldRailLink(haltId, link.ToSiteId, secondLine, secondBridges, secondOverpasses,
                    secondTunnels, secondViaducts));
        }

        private static void SplitBridges(IReadOnlyList<WorldRailBridge> decks, IReadOnlyList<Vector3> centerline,
            int k, List<WorldRailBridge> first, List<WorldRailBridge> second)
        {
            foreach (var deck in decks)
            {
                var midpoint = (deck.StartXZ + deck.EndXZ) * 0.5f;
                if (NearestPoint(centerline, midpoint) < k)
                    first.Add(deck);
                else
                    second.Add(deck);
            }
        }

        private static int NearestPoint(IReadOnlyList<Vector3> centerline, Vector2 point)
        {
            var nearest = 0;
            var best = float.PositiveInfinity;
            for (var i = 0; i < centerline.Count; i++)
            {
                var dx = centerline[i].x - point.x;
                var dz = centerline[i].z - point.y;
                var d = dx * dx + dz * dz;
                if (d >= best)
                    continue;
                best = d;
                nearest = i;
            }
            return nearest;
        }

        private static void SplitPlaceholders(IReadOnlyList<WorldRailPlaceholder> placeholders, int k,
            List<WorldRailPlaceholder> first, List<WorldRailPlaceholder> second)
        {
            foreach (var placeholder in placeholders)
            {
                if (placeholder.LastPoint <= k)
                {
                    first.Add(placeholder);
                    continue;
                }
                if (placeholder.FirstPoint >= k)
                {
                    second.Add(new WorldRailPlaceholder(placeholder.FirstPoint - k, placeholder.LastPoint - k,
                        placeholder.Start, placeholder.End, placeholder.LengthMeters));
                    continue;
                }
                throw new InvalidOperationException("Rail placeholder straddles halt split point " + k + ".");
            }
        }
    }
}
