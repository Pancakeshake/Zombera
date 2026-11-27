using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Stage 28's ring-clip call site: collects every region city's arterial-ring rect from the same
    ///     template/seed the city was generated with, then clips imported highways at those rings.
    /// </summary>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        /// <summary>
        ///     Arterial-ring bounds for every region site, resolved exactly as the city is generated
        ///     (<see cref="CityRegionSiteLayoutUtility.ApplySiteToLayout"/> + the per-site layout seed).
        /// </summary>
        private List<Rect> CollectRegionRingRects()
        {
            var rects = new List<Rect>(16);
            var region = ActiveRegionAsset;
            var template = Layout;
            if (region == null || template == null)
                return rects;

            var regionSeed = ResolveRegionSeed();
            for (var i = 0; i < region.SiteCount; i++)
            {
                var site = region.GetSite(i);
                if (site == null || template.UseOrganicStreetLayout || !site.generateArterialRing)
                    continue;

                var siteLayout = ApplySiteToLayout(template, site);
                var siteSeed = ResolveSiteSeed(site, regionSeed, i);
                siteLayout.GetTerrainFlattenBounds(site.centerXZ, siteSeed, out var inner, out _);
                if (inner.width > 0f && inner.height > 0f)
                    rects.Add(inner);
            }

            return rects;
        }

        /// <summary>
        ///     Clips imported artifact highways at the first city ring each end enters, then welds the T
        ///     point into the nearest city polyline. A no-op when every highhway already stops outside.
        /// </summary>
        private int ClipImportedHighwaysAtRings(RoadNetworkRuntime network)
        {
            var rings = CollectRegionRingRects();
            if (rings.Count == 0)
                return 0;

            var clipped = InterCityHighwayRingClip.Apply(network, rings, out var tJunctions);
            if (clipped > 0)
            {
                Debug.Log(
                    "[CityPrefabRoadNetworkBuilder] Ring-clipped " + clipped +
                    " imported highway end(s); T-junctions welded=" + tJunctions + ".", this);
            }

            return clipped;
        }
    }
}
