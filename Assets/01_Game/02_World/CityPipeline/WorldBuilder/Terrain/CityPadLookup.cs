using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Site↔pad pairing by identity.
    /// </summary>
    /// <remarks>
    ///     The pad list is produced by <see cref="CityPadCoreUtility.BuildCityCorePads"/>, which can skip
    ///     a site (unresolved arterial bounds, hydrology setback) while still appending the pads it did
    ///     build. Any shared loop index over <c>CitySites</c> and <c>CityPads</c> therefore silently
    ///     shifts every pair after the first skipped site — a city gets another city's pad height, and a
    ///     pad plateau is re-stamped at another city's centre. Measured on the built world (Large, seed 1,
    ///     region seed 1589847769): 21 of 22 pads sat within 44 m of their city, one sat 609 m away, and a
    ///     re-derivation of the pad list produced 19 pads for 22 sites.
    ///     Nothing positional may pair these two lists; go through this class.
    /// </remarks>
    public static class CityPadLookup
    {
        /// <summary>Sentinel <see cref="CityFlattenPad.SiteIndex"/> for a pad with no owning site.</summary>
        public const int NoSiteIndex = -1;

        /// <summary>
        ///     Finds the pad belonging to <paramref name="site"/>. Prefers a stable-id match, falls back to
        ///     the positional <see cref="CityFlattenPad.SiteIndex"/> pairing, and finally to the nearest pad
        ///     whose centre is within <paramref name="nearCenterToleranceMeters"/>.
        /// </summary>
        /// <param name="siteIndex">Index of <paramref name="site"/> in the site list, or -1 when unknown.</param>
        /// <param name="nearCenterToleranceMeters">
        ///     Radius for the last-resort centre match. Pass 0 to disable it. Only meaningful for pads that
        ///     still carry a real <see cref="CityFlattenPad.SiteIndex"/> (= the region has not been replanned).
        /// </param>
        public static CityFlattenPad FindPadForSite(
            IReadOnlyList<CityFlattenPad> pads,
            WorldCitySite site,
            int siteIndex,
            ulong siteStableId,
            float nearCenterToleranceMeters = 0f)
        {
            if (pads == null || site == null)
                return null;

            if (siteStableId != 0UL)
            {
                for (var i = 0; i < pads.Count; i++)
                {
                    var pad = pads[i];
                    if (pad != null && pad.SiteStableId == siteStableId)
                        return pad;
                }
            }

            if (siteIndex >= 0)
            {
                for (var i = 0; i < pads.Count; i++)
                {
                    var pad = pads[i];
                    if (pad != null && pad.SiteIndex == siteIndex)
                        return pad;
                }
            }

            return nearCenterToleranceMeters > 0f
                ? FindNearestPad(pads, site.CenterXZ, nearCenterToleranceMeters)
                : null;
        }

        /// <summary>
        ///     Nearest pad to <paramref name="centerXZ"/> within <paramref name="toleranceMeters"/>, or null.
        /// </summary>
        public static CityFlattenPad FindNearestPad(
            IReadOnlyList<CityFlattenPad> pads,
            Vector2 centerXZ,
            float toleranceMeters)
        {
            if (pads == null || toleranceMeters <= 0f)
                return null;

            var best = (CityFlattenPad)null;
            var bestSqr = toleranceMeters * toleranceMeters;
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null)
                    continue;

                var sqr = (pad.CenterXZ - centerXZ).sqrMagnitude;
                if (sqr > bestSqr)
                    continue;

                bestSqr = sqr;
                best = pad;
            }

            return best;
        }

        /// <summary>
        ///     Copies identity from <paramref name="site"/> onto <paramref name="pad"/>.
        ///     Every pad built from a real site must go through this so identity never depends on order.
        /// </summary>
        public static void BindSite(CityFlattenPad pad, WorldCitySite site, int siteIndex)
        {
            if (pad == null)
                return;

            pad.SiteIndex = siteIndex;
            pad.SiteStableId = site?.StableId ?? 0UL;
            pad.SiteType = site?.SiteType;
            // A city keeps the natural relief; only each building's footprint is levelled downstream.
            pad.PartialGrading = site != null &&
                                 (site.SiteType == CitySiteType.City ||
                                  site.SiteType == CitySiteType.Metropolis);
        }

        /// <summary>
        ///     Returns the index of the site that owns <paramref name="pad"/> in
        ///     <paramref name="sites"/>, or -1 when it cannot be resolved.
        /// </summary>
        public static int ResolveSiteIndex(IReadOnlyList<WorldCitySite> sites, CityFlattenPad pad)
        {
            if (sites == null || pad == null)
                return -1;

            if (pad.SiteStableId != 0UL)
            {
                for (var i = 0; i < sites.Count; i++)
                {
                    if (sites[i] != null && sites[i].StableId == pad.SiteStableId)
                        return i;
                }
            }

            if (pad.SiteIndex >= 0 && pad.SiteIndex < sites.Count && sites[pad.SiteIndex] != null)
                return pad.SiteIndex;

            return -1;
        }

        /// <summary>
        ///     Index of the pad owned by the site with <paramref name="siteIndex"/>/<paramref name="siteStableId"/>,
        ///     or -1. Never falls back to a bare positional pairing: when no pad in the list carries identity at
        ///     all (a list persisted before pad identity existed, or a hand-built test list) the caller must use
        ///     <see cref="CityPadCoreUtility.ResolveReservedOffset"/>, which owns that legacy decision.
        /// </summary>
        public static int IndexOfPadForSite(
            IReadOnlyList<CityFlattenPad> pads,
            int siteIndex,
            ulong siteStableId)
        {
            if (pads == null)
                return -1;

            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null)
                    continue;
                if (siteStableId != 0UL && pad.SiteStableId == siteStableId)
                    return i;
            }

            if (siteIndex < 0)
                return -1;

            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad != null && pad.SiteIndex == siteIndex)
                    return i;
            }

            return -1;
        }
    }
}
