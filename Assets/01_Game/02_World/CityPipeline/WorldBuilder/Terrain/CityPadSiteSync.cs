using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Copies pad state onto the owning city sites by <b>identity</b>.
    /// </summary>
    /// <remarks>
    ///     Replaces the positional <c>sites[i] ↔ pads[i]</c> loops that <see cref="Stages.ReserveCityPadsStage"/>
    ///     and <see cref="Stages.ApplyCityPadsStage"/> used to run. Those loops were only correct while the pad
    ///     list stayed exactly parallel with the site list; one skipped site (arterial bounds unresolved, or the
    ///     hydrology setback after the carve) shifted every later pair, so a city took another city's pad
    ///     height and the pad plateau was re-stamped at the wrong centre.
    /// </remarks>
    public static class CityPadSiteSync
    {
        /// <summary>Result of a site↔pad sync pass.</summary>
        public readonly struct Result
        {
            public Result(int paired, int missingPads, int orphanPads)
            {
                Paired = paired;
                MissingPads = missingPads;
                OrphanPads = orphanPads;
            }

            /// <summary>Number of sites that found their own pad.</summary>
            public int Paired { get; }

            /// <summary>Number of sites left with no pad (the city would sit on unflattened terrain).</summary>
            public int MissingPads { get; }

            /// <summary>Number of pads not claimed by any site.</summary>
            public int OrphanPads { get; }

            public bool IsClean => MissingPads == 0 && OrphanPads == 0;
        }

        /// <summary>
        ///     Copies <see cref="CityFlattenPad.TargetHeightWorldY"/> and highway-entry state onto each site
        ///     that owns a pad, by stable id (falling back to the pad's positional site index).
        /// </summary>
        public static Result SyncSitePadHeights(
            WorldSitePlan sites,
            IReadOnlyList<CityFlattenPad> pads)
        {
            if (sites?.CitySites == null || pads == null || pads.Count == 0)
                return default;

            var claimed = new bool[pads.Count];
            var paired = 0;
            var missing = 0;

            for (var i = 0; i < sites.CitySites.Count; i++)
            {
                var site = sites.CitySites[i];
                if (site == null)
                    continue;

                var padIndex = CityPadLookup.IndexOfPadForSite(pads, i, site.StableId);
                if (padIndex < 0)
                    padIndex = CityPadCoreUtility.ResolveReservedOffset(pads, site, i);

                if (padIndex < 0)
                {
                    missing++;
                    continue;
                }

                claimed[padIndex] = true;
                paired++;
                ApplyPadToSite(site, pads[padIndex]);
            }

            var orphans = 0;
            for (var i = 0; i < claimed.Length; i++)
            {
                if (!claimed[i] && pads[i] != null)
                    orphans++;
            }

            return new Result(paired, missing, orphans);
        }

        private static void ApplyPadToSite(WorldCitySite site, CityFlattenPad pad)
        {
            if (pad == null)
                return;

            site.PadHeightWorldY = pad.TargetHeightWorldY;

            if (pad.HasHighwayEntry)
            {
                site.HighwayEntryXZ = pad.HighwayEntryXZ;
                site.HighwayEntryHeightWorldY = pad.PartialGrading ? pad.HighwayEntryHeightWorldY : pad.TargetHeightWorldY;
                pad.HighwayEntryHeightWorldY = site.HighwayEntryHeightWorldY;
                if (site.HighwayEntryEdgeLengthMeters < 0.01f)
                    site.HighwayEntryEdgeLengthMeters = 1f;
            }
            else if (site.HasHighwayEntry && !pad.PartialGrading)
            {
                site.HighwayEntryHeightWorldY = pad.TargetHeightWorldY;
            }

            if (!pad.IsCoastal)
                return;

            site.IsCoastal = true;
            site.SeawardNormalXZ = pad.SeawardNormalXZ;
            site.CoastExposure01 = pad.CoastExposure01;
        }
    }
}
