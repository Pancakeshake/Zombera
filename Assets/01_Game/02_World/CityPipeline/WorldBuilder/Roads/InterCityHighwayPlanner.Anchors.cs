using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>City layout inputs and per-plan street terminal cache.</summary>
    /// <remarks>
    ///     The 2-argument <c>CityPadCoreUtility.TryResolveCorePlateau(site, margin, out …)</c> heuristic
    ///     (0.55 × half + 30) is only correct for a caller that genuinely has no city layout. Every
    ///     world-build caller has one — <see cref="CityPrefabRoadNetworkBuilder.Layout"/> — and the same
    ///     region seed <c>BuildCityCorePads</c> passes, so passing them keeps the highway anchor on the
    ///     city's actual arterial ring.
    /// </remarks>
    public readonly struct InterCityHighwayAnchorSource
    {
        public InterCityHighwayAnchorSource(CityMathRoadLayout template, int regionSeed)
            : this(template, regionSeed, null)
        {
        }

        internal InterCityHighwayAnchorSource(
            CityMathRoadLayout template, int regionSeed, RoadNetworkSettings settings,
            RoadNetworkSettings citySettings = null, InlandWaterFootprintPlan water = null)
        {
            Template = template;
            RegionSeed = regionSeed;
            _settings = settings;
            _citySettings = citySettings;
            _water = water;
            _organicAnchors = template?.UseOrganicStreetLayout == true ? new() : null;
            _streetEndAnchors = template?.UseOrganicStreetLayout == true ? new() : null;
        }

        private readonly RoadNetworkSettings _settings;
        private readonly RoadNetworkSettings _citySettings;
        private readonly InlandWaterFootprintPlan _water;
        private readonly Dictionary<(int Index, Vector2 Center, Vector2 Half, int Seed),
            List<(Vector2 Terminal, Vector2 Outward)>> _organicAnchors;
        private readonly Dictionary<(int Index, Vector2 Center, Vector2 Half, int Seed),
            List<(Vector2 Terminal, Vector2 Outward)>> _streetEndAnchors;

        public CityMathRoadLayout Template { get; }
        public int RegionSeed { get; }

        /// <summary>True when a layout template is available; false keeps the heuristic path.</summary>
        public bool HasLayout => Template != null;

        internal InterCityHighwayAnchorSource WithSettings(RoadNetworkSettings settings) =>
            _organicAnchors == null || ReferenceEquals(_settings, settings)
                ? this
                : new InterCityHighwayAnchorSource(Template, RegionSeed, settings, _citySettings, _water);

        internal IReadOnlyList<(Vector2 Terminal, Vector2 Outward)> GetOrganicAnchors(
            int siteIndex, WorldCitySite site)
        {
            var half = new Vector2(site.HalfWidthMeters, site.HalfDepthMeters);
            var key = (siteIndex, site.CenterXZ, half, site.LayoutSeed);
            if (_organicAnchors.TryGetValue(key, out var anchors))
                return anchors;

            var hub = new CityHubSite
            {
                centerXZ = site.CenterXZ,
                halfWidthMeters = half.x,
                halfDepthMeters = half.y,
                layoutSeed = site.LayoutSeed,
                generateStreetGrid = true
            };
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(Template, hub);
            var seed = CityRegionSiteLayoutUtility.ResolveSiteSeed(hub, RegionSeed, siteIndex);
            anchors = CityMathRoadLayoutGenerator.CollectOrganicHighwayAnchors(
                layout, layout.Resolve(seed), _citySettings != null ? _citySettings : _settings,
                _settings != null ? _settings.highwayWidth : 12f, _water);
            _organicAnchors.Add(key, anchors);
            return anchors;
        }

        /// <summary>
        ///     The city's own open street ends, for a plan with no terrain to route on: a straight chord still has
        ///     to end on a real street, not on a pad-edge point no street reaches.
        /// </summary>
        internal IReadOnlyList<(Vector2 Terminal, Vector2 Outward)> GetStreetEndAnchors(
            int siteIndex, WorldCitySite site)
        {
            var half = new Vector2(site.HalfWidthMeters, site.HalfDepthMeters);
            var key = (siteIndex, site.CenterXZ, half, site.LayoutSeed);
            if (_streetEndAnchors.TryGetValue(key, out var anchors))
                return anchors;

            var hub = new CityHubSite
            {
                centerXZ = site.CenterXZ,
                halfWidthMeters = half.x,
                halfDepthMeters = half.y,
                layoutSeed = site.LayoutSeed,
                generateStreetGrid = true
            };
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(Template, hub);
            var seed = CityRegionSiteLayoutUtility.ResolveSiteSeed(hub, RegionSeed, siteIndex);
            anchors = CityMathRoadLayoutGenerator.CollectOrganicHighwayFallbackAnchors(
                layout, layout.Resolve(seed), _citySettings != null ? _citySettings : _settings, _water);
            _streetEndAnchors.Add(key, anchors);
            return anchors;
        }
    }

    /// <summary>Plateau-edge anchor selection for inter-city highways.</summary>
    public sealed partial class InterCityHighwayPlanner
    {
        private static bool _loggedHeuristicAnchor;
        private static bool _loggedRingAnchorFallback;

        /// <summary>
        ///     The anchor rect for a caller with no city layout (legacy / synthetic callers only).
        /// </summary>
        public static bool ResolvePlateauRect(
            WorldCitySite site,
            LandformProfile landforms,
            out Rect plateau) =>
            ResolvePlateauRect(default, 0, site, landforms, out plateau);

        /// <summary>
        ///     Organic cities use the full footprint plus the flat margin. Legacy ring cities use
        ///     the arterial-ring bounds plus the same margin.
        /// </summary>
        public static bool ResolvePlateauRect(
            InterCityHighwayAnchorSource anchors,
            int siteIndex,
            WorldCitySite site,
            LandformProfile landforms,
            out Rect plateau)
        {
            plateau = default;
            if (site == null)
                return false;

            var margin = CityPadCoreUtility.FlatMarginMeters(landforms);
            if (anchors.Template?.UseOrganicStreetLayout == true)
                return CityPadCoreUtility.TryResolveCityPadPlateau(
                    anchors.Template, site, anchors.RegionSeed, siteIndex, margin, out plateau);

            if (anchors.HasLayout &&
                CityPadCoreUtility.TryResolveCorePlateau(
                    anchors.Template, site, anchors.RegionSeed, siteIndex, margin, out plateau) &&
                plateau.width > 1f && plateau.height > 1f)
                return true;

            if (anchors.HasLayout)
                LogRingAnchorFallbackOnce(site);
            else
                LogHeuristicAnchorOnce(site);

            if (CityPadCoreUtility.TryResolveCorePlateau(site, margin, out plateau) &&
                plateau.width > 1f && plateau.height > 1f)
                return true;

            var halfW = Mathf.Max(40f, site.HalfWidthMeters);
            var halfD = Mathf.Max(40f, site.HalfDepthMeters);
            plateau = Rect.MinMaxRect(
                site.CenterXZ.x - halfW,
                site.CenterXZ.y - halfD,
                site.CenterXZ.x + halfW,
                site.CenterXZ.y + halfD);
            return true;
        }

        /// <summary>Anchor for a caller with no city layout (legacy / synthetic callers only).</summary>
        public static Vector2 ResolveSiteAnchor(
            WorldCitySite site,
            Vector2 toward,
            LandformProfile landforms,
            IWorldTerrainQuery terrainQuery,
            int faceRank) =>
            ResolveSiteAnchor(default, 0, site, toward, landforms, terrainQuery, faceRank);

        /// <summary>
        ///     Organic cities pin to the extension of a street terminal. Legacy cities pin to the
        ///     face midpoint of the ring plus its flat margin.
        /// </summary>
        public static Vector2 ResolveSiteAnchor(
            InterCityHighwayAnchorSource anchors,
            int siteIndex,
            WorldCitySite site,
            Vector2 toward,
            LandformProfile landforms,
            IWorldTerrainQuery terrainQuery,
            int faceRank)
        {
            if (site == null)
                return toward;

            if (TryResolveOrganicSiteApproach(
                    anchors, siteIndex, site, toward, landforms, faceRank, out var approach, out _))
                return approach;

            ResolvePlateauRect(anchors, siteIndex, site, landforms, out var plateau);
            var center = plateau.center;
            var halfW = Mathf.Max(1f, plateau.width * 0.5f);
            var halfD = Mathf.Max(1f, plateau.height * 0.5f);
            var faces = new Vector2[4];
            InterCitySiteFootprintUtility.CollectCardinalFaceOutwards(center, toward, faces);
            var rank = Mathf.Clamp(faceRank, 0, faces.Length - 1);
            var outward = faces[rank];

            // Prefer flattest among the first two facing options when faceRank==0.
            if (faceRank == 0)
            {
                var best = faces[0];
                var bestScore = ScoreFace(center, halfW, halfD, best, terrainQuery, site);
                for (var i = 1; i < 2; i++)
                {
                    var score = ScoreFace(center, halfW, halfD, faces[i], terrainQuery, site);
                    if (score >= bestScore)
                        continue;
                    bestScore = score;
                    best = faces[i];
                }

                outward = best;
            }

            return InterCitySiteFootprintUtility.ResolveEdgePointOnFace(center, halfW, halfD, outward);
        }

        private static bool HasOrganicSiteAnchors(InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site) =>
            anchors.Template?.UseOrganicStreetLayout != true ||
            // A town whose every open street end is blocked (a meandering river through its
            // reservation does it) still needs a highway terminal; ResolveSiteAnchor falls back to
            // the plateau face, so the edge is routed with the normal cost field instead of failing.
            site != null;

        private static float MeasureAnchorPlateauOffset(Vector2 anchor, Rect plateau, bool organic) =>
            organic && plateau.Contains(anchor) ? 0f : InterCitySiteFootprintUtility.DistanceToRectEdge(anchor, plateau);

        private static bool TryResolveSafeSiteAnchor(
            InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site, Vector2 toward,
            LandformProfile landforms, IWorldTerrainQuery terrainQuery, int rank,
            IReadOnlyList<Rect> foreignRings, out Vector2 approach)
        {
            if (anchors.Template?.UseOrganicStreetLayout != true)
            {
                approach = ResolveSiteAnchor(anchors, siteIndex, site, toward, landforms, terrainQuery, rank);
                return true;
            }

            if (TryResolveOrganicSiteApproach(
                    anchors, siteIndex, site, toward, landforms, rank, out approach, out var terminal))
                return !SegmentCrossesAnyRect(terminal, approach, foreignRings);
            // No usable street end: use the plateau edge. The highway is then routed by the same
            // cost field, which bridges the river, instead of leaving the town off the network.
            // With NO TERRAIN QUERY there is no cost field to route on - a straight chord cannot join a
            // pad edge, so it takes a real street end instead of leaving a zero-length lead.
            if (terrainQuery == null &&
                TryResolveStreetEndSiteApproach(
                    anchors, siteIndex, site, toward, landforms, rank, out approach, out var streetTerminal))
                return !SegmentCrossesAnyRect(streetTerminal, approach, foreignRings);
            approach = ResolvePlateauRect(anchors, siteIndex, site, landforms, out var plateau) &&
                       plateau.width > 1f && plateau.height > 1f
                ? ResolveSiteAnchor(anchors, siteIndex, site, toward, landforms, terrainQuery, rank)
                : site.CenterXZ;
            return true;
        }

        private static IReadOnlyList<Rect> IncludeOrganicCityFootprints(
            IReadOnlyList<Rect> foreignRings, InterCityHighwayAnchorSource anchors, LandformProfile landforms,
            int indexA, WorldCitySite siteA, int indexB, WorldCitySite siteB)
        {
            if (anchors.Template?.UseOrganicStreetLayout != true)
                return foreignRings;

            var obstacles = foreignRings != null ? new List<Rect>(foreignRings) : new List<Rect>(2);
            if (ResolvePlateauRect(anchors, indexA, siteA, landforms, out var a))
                obstacles.Add(a);
            if (ResolvePlateauRect(anchors, indexB, siteB, landforms, out var b))
                obstacles.Add(b);
            return obstacles;
        }

        private static bool TryResolveOrganicSiteApproach(
            InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site, Vector2 toward,
            LandformProfile landforms, int faceRank, out Vector2 approach, out Vector2 terminal)
        {
            approach = default;
            terminal = default;
            if (anchors.Template?.UseOrganicStreetLayout != true)
                return false;

            return TryResolveOrganicSiteApproach(
                anchors.GetOrganicAnchors(siteIndex, site), anchors, siteIndex, site, toward, landforms,
                faceRank, out approach, out terminal);
        }

        /// <summary>
        ///     Same approach, from an explicit candidate list (the street-end fallback uses its own list).
        /// </summary>
        private static bool TryResolveOrganicSiteApproach(
            IReadOnlyList<(Vector2 Terminal, Vector2 Outward)> candidates,
            InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site, Vector2 toward,
            LandformProfile landforms, int faceRank, out Vector2 approach, out Vector2 terminal)
        {
            approach = default;
            terminal = default;
            if (!CityMathRoadLayoutGenerator.TryPickOrganicHighwayAnchor(
                    candidates, site.CenterXZ, toward, faceRank, out terminal, out var outward))
                return false;

            // Route outside the city envelope. The terminal joins it on a straight continuation of the city road.
            ResolvePlateauRect(anchors, siteIndex, site, landforms, out var plateau);
            var distance = Mathf.Max(HighwayCityJoinBuilder.WeldGroupJoinMeters + 6f,
                CityMathRoadLayoutGenerator.ResolveOrganicRayExitDistance(plateau, terminal, outward) + 6f);
            approach = terminal + outward * distance;
            return true;
        }

        private static bool TryResolveStreetEndSiteApproach(
            InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site, Vector2 toward,
            LandformProfile landforms, int faceRank, out Vector2 approach, out Vector2 terminal) =>
            TryResolveOrganicSiteApproach(
                anchors.GetStreetEndAnchors(siteIndex, site), anchors, siteIndex, site, toward, landforms,
                faceRank, out approach, out terminal);

        private static Vector2 ResolveOrganicTerminal(
            InterCityHighwayAnchorSource anchors, int siteIndex, WorldCitySite site, Vector2 toward,
            LandformProfile landforms, Vector2 approach, bool useStreetEnds)
        {
            for (var faceRank = 0; faceRank < MaxFaceRetries * 2; faceRank++)
                if (TryResolveOrganicSiteApproach(anchors, siteIndex, site, toward, landforms, faceRank,
                        out var candidate, out var terminal) && (candidate - approach).sqrMagnitude < 0.01f)
                    return terminal;

            if (!useStreetEnds)
                return approach;
            var streetEnds = anchors.GetStreetEndAnchors(siteIndex, site);
            for (var faceRank = 0; faceRank < MaxFaceRetries * 2; faceRank++)
                if (TryResolveOrganicSiteApproach(streetEnds, anchors, siteIndex, site, toward, landforms, faceRank,
                        out var candidate, out var terminal) && (candidate - approach).sqrMagnitude < 0.01f)
                    return terminal;
            return approach;
        }

        private static float ConnectOrganicTerminal(
            RoadNetworkRuntime network, HashSet<Vector2> connectedTerminals, InterCityHighwayAnchorSource anchors,
            LandformProfile landforms, float width, bool regional, ref int roadId, int index, WorldCitySite site,
            Vector2 toward, ref Vector2 routeEndpoint, bool useStreetEnds)
        {
            if (connectedTerminals == null)
                return 0f;

            var terminal = ResolveOrganicTerminal(anchors, index, site, toward, landforms, routeEndpoint, useStreetEnds);
            var length = Vector2.Distance(routeEndpoint, terminal);
            if (length > 0.1f && connectedTerminals.Add(terminal))
                network.AddRoad(new RoadPolyline
                {
                    id = roadId++,
                    roadClass = RoadClass.Highway,
                    widthMeters = width,
                    isRegionalConnector = regional,
                    preserveWorldPath = true,
                    pointsXZ = new List<Vector2> { terminal, routeEndpoint }
                });

            routeEndpoint = terminal;
            return length;
        }

        private static void LogHeuristicAnchorOnce(WorldCitySite site)
        {
            if (_loggedHeuristicAnchor)
                return;
            _loggedHeuristicAnchor = true;
            Debug.LogWarning(
                "[InterCityHighwayPlanner] no city layout template for highway anchors; using the " +
                "0.55 x half-extent heuristic (first site: " + (site != null ? site.DisplayName : "null") +
                "). Pass the builder layout so anchors land on the arterial ring.");
        }

        private static void LogRingAnchorFallbackOnce(WorldCitySite site)
        {
            if (_loggedRingAnchorFallback)
                return;
            _loggedRingAnchorFallback = true;
            Debug.LogWarning(
                "[InterCityHighwayPlanner] the city layout produced no arterial ring bounds for highway " +
                "anchors (first site: " + (site != null ? site.DisplayName : "null") + "); using the heuristic.");
        }

        private static float ScoreFace(
            Vector2 center,
            float halfW,
            float halfD,
            Vector2 outward,
            IWorldTerrainQuery terrainQuery,
            WorldCitySite site)
        {
            var edge = InterCitySiteFootprintUtility.ResolveEdgePointOnFace(center, halfW, halfD, outward);
            var slope = 45f;
            if (terrainQuery != null && terrainQuery.TrySample(edge, out var sample))
                slope = sample.SlopeDegrees;

            // Penalize seaward faces for coastal sites.
            var coastalPenalty = 0f;
            if (site != null && site.IsCoastal && site.SeawardNormalXZ.sqrMagnitude > 0.01f)
            {
                var sea = site.SeawardNormalXZ.normalized;
                coastalPenalty = Mathf.Max(0f, Vector2.Dot(outward, sea)) * 40f;
            }

            return slope + coastalPenalty;
        }
    }
}
