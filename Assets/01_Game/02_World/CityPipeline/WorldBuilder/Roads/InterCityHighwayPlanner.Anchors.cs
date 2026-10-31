using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Ring-anchor inputs: the city layout template and region seed the pad builder uses.</summary>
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
        {
            Template = template;
            RegionSeed = regionSeed;
        }

        public CityMathRoadLayout Template { get; }
        public int RegionSeed { get; }

        /// <summary>True when a layout template is available; false keeps the heuristic path.</summary>
        public bool HasLayout => Template != null;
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
        ///     The highway anchor rect: the city's arterial-ring bounds plus the flat margin, resolved
        ///     exactly as <c>BuildCityCorePads</c> resolves a pad (same template, region seed and site index).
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

            // The margin is the authored flat margin (LandformProfile.CityPadFlatMarginMeters, default 30 m)
            // — the same value the pad builder expands the ring by, so anchor and pad agree.
            var margin = CityPadCoreUtility.FlatMarginMeters(landforms);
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
        ///     The face midpoint of the ring-plus-margin rect — i.e. the ring's outer edge plus the flat
        ///     margin — picked from the flattest of the facing cardinal options when <paramref name="faceRank"/>
        ///     is 0.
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
