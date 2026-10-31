using System;
using System.Reflection;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Shared per-site layout cloning and arterial flatten bounds for region cities.</summary>
    public static class CityRegionSiteLayoutUtility
    {
        public static CityMathRoadLayout ApplySiteToLayout(CityMathRoadLayout template, CityHubSite site)
        {
            var clone = CloneLayout(template);
            clone.centerXZ = site.centerXZ;
            clone.layoutSeed = site.layoutSeed;
            clone.generateStreetGrid = site.generateStreetGrid;
            clone.generateArterialRing = site.generateArterialRing;
            clone.generateHighwayExits = site.generateHighwayExits;
            clone.guaranteedHighwayExitCount = Mathf.Max(2, site.guaranteedHighwayExitCount);
            clone.randomizeCityExtents = false;
            clone.cityRadiusMeters = Mathf.Max(site.halfWidthMeters, site.halfDepthMeters);
            clone.cityHalfWidthMinMeters = site.halfWidthMeters;
            clone.cityHalfWidthMaxMeters = site.halfWidthMeters;
            clone.cityHalfDepthMinMeters = site.halfDepthMeters;
            clone.cityHalfDepthMaxMeters = site.halfDepthMeters;
            return clone;
        }

        /// <summary>
        ///     Field-for-field clone of the layout template. Replaces the
        ///     <c>JsonUtility.FromJson(JsonUtility.ToJson(template))</c> round-trip: that call is a native
        ///     ECall, so the offline chain could not resolve an arterial ring at all. Every field of
        ///     <see cref="CityMathRoadLayout"/> is a public serialized field, so a reflection copy covers the
        ///     same set JsonUtility would — <c>[NonSerialized]</c> fields are skipped on both sides.
        /// </summary>
        public static CityMathRoadLayout CloneLayout(CityMathRoadLayout template)
        {
            var clone = new CityMathRoadLayout();
            if (template == null)
                return clone;

            var fields = typeof(CityMathRoadLayout).GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.IsNotSerialized)
                    continue;
                field.SetValue(clone, field.GetValue(template));
            }

            return clone;
        }

        public static int ResolveSiteSeed(CityHubSite site, int regionSeed, int siteIndex)
        {
            if (site.layoutSeed != 0)
                return site.layoutSeed;

            var mixed = regionSeed ^ ((siteIndex + 1) * unchecked((int)0x9E3779B9));
            return mixed == 0 ? 12345 : mixed;
        }

        /// <summary>
        ///     City footprint plateau (full layout bounds). Falloff is applied outward by the flattener.
        /// </summary>
        public static bool TryResolveCityPadPlateauBounds(
            CityMathRoadLayout template,
            CityHubSite site,
            int siteSeed,
            out Rect plateauBoundsXZ)
        {
            plateauBoundsXZ = default;
            if (template == null || site == null)
                return false;

            var siteLayout = ApplySiteToLayout(template, site);
            siteLayout.GetTerrainFlattenBounds(site.centerXZ, siteSeed, out _, out plateauBoundsXZ);
            return plateauBoundsXZ.width > 0f && plateauBoundsXZ.height > 0f;
        }

        /// <summary>
        ///     Arterial pad with a tight outer fade band — the ring, not the whole city.
        /// </summary>
        public static bool TryResolveArterialPadBounds(
            CityMathRoadLayout template,
            CityHubSite site,
            int siteSeed,
            float outerMarginMeters,
            out Rect innerBoundsXZ,
            out Rect outerBoundsXZ)
        {
            innerBoundsXZ = default;
            outerBoundsXZ = default;
            if (template == null || site == null)
                return false;

            var siteLayout = ApplySiteToLayout(template, site);
            siteLayout.GetTerrainFlattenBounds(site.centerXZ, siteSeed, out innerBoundsXZ, out _);
            if (innerBoundsXZ.width <= 0f || innerBoundsXZ.height <= 0f)
                return false;

            outerBoundsXZ = ExpandRect(innerBoundsXZ, Mathf.Max(1f, outerMarginMeters));
            return true;
        }

        /// <summary>
        ///     The city's full terrain footprint — the area the city actually occupies.
        /// </summary>
        /// <remarks>
        ///     This is the size a <b>city pad</b> must be carved to. The arterial ring
        ///     (<see cref="TryResolveArterialPadBounds"/>) is a street-layout feature — the loop road inside
        ///     the city — and is deliberately smaller, so a pad sized to the ring leaves the outer city
        ///     standing on unflattened ground (measured: pads 1194x1154 carrying a 1520x1320 city, a 239 m
        ///     shortfall on a metropolis). Highway anchors still want the ring, because a highway terminates
        ///     at the ring edge rather than out on the footprint.
        /// </remarks>
        public static bool TryResolveCityFootprintBounds(
            CityMathRoadLayout template,
            CityHubSite site,
            int siteSeed,
            out Rect footprintBoundsXZ)
        {
            footprintBoundsXZ = default;
            if (template == null || site == null)
                return false;

            var siteLayout = ApplySiteToLayout(template, site);
            siteLayout.GetTerrainFlattenBounds(site.centerXZ, siteSeed, out _, out footprintBoundsXZ);
            return footprintBoundsXZ.width > 0f && footprintBoundsXZ.height > 0f;
        }

        public static Rect ExpandRect(Rect rect, float meters) =>
            Rect.MinMaxRect(rect.xMin - meters, rect.yMin - meters, rect.xMax + meters, rect.yMax + meters);
    }
}
