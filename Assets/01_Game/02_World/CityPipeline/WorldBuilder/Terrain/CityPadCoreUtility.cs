using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Arterial-ring + flat-margin plateau cores. Escarpments use noisy slopes + talus;
    ///     outside that band, natural landforms/erosion own the field.
    /// </summary>
    public static partial class CityPadCoreUtility
    {
        public const float DefaultFlatMarginMeters = 30f;
        public const float DefaultPlateauSlopeMeters = 180f;

        public static float FlatMarginMeters(LandformProfile landforms) =>
            landforms != null
                ? Mathf.Max(0f, landforms.CityPadFlatMarginMeters)
                : DefaultFlatMarginMeters;

        public static float PlateauSlopeMeters(LandformProfile landforms) =>
            landforms != null
                ? landforms.CityPadPlateauSlopeMeters
                : DefaultPlateauSlopeMeters;

        /// <summary>
        ///     Builds pads whose plateau is arterial bounds expanded by flat margin (~30m).
        /// </summary>
        public static void BuildCityCorePads(
            WorldSitePlan sites,
            CityPrefabRoadNetworkBuilder builder,
            LandformField landforms,
            LandformProfile landformProfile,
            float pruneMargin,
            List<CityFlattenPad> pads)
        {
            BuildCityCorePads(
                sites,
                builder,
                landforms,
                landformProfile,
                pruneMargin,
                hydrology: null,
                hydrologySetbackMeters: 0f,
                pads: pads);
        }

        public static void BuildCityCorePads(
            WorldSitePlan sites,
            CityPrefabRoadNetworkBuilder builder,
            LandformField landforms,
            LandformProfile landformProfile,
            float pruneMargin,
            HydrologyPlan hydrology,
            float hydrologySetbackMeters,
            List<CityFlattenPad> pads,
            IReadOnlyList<CityFlattenPad> reservedPads = null) =>
            BuildCityCorePads(
                sites,
                builder,
                landforms,
                landformProfile,
                pruneMargin,
                hydrology,
                hydrologySetbackMeters,
                pads,
                reservedPads ?? System.Array.Empty<CityFlattenPad>(),
                out _);

        /// <summary>
        ///     Builds the pad list, optionally reusing identities from a previously reserved pad list.
        /// </summary>
        /// <param name="reservedPads">
        ///     Pads already stamped by <see cref="Stages.ReserveCityPadsStage"/> (Planning Field). A site that
        ///     already owns one of these is <b>already hydrology-pruned</b>
        ///     (<see cref="HydrologyPlanFilter.PruneCityPads"/> ran at Solve Hydrology), so the conservative
        ///     <paramref name="hydrologySetbackMeters"/> rejection must not drop it. Re-applying the setback
        ///     after the carve is exactly what silently shortened the pad list (measured: 22 sites → 19 pads),
        ///     which then shifted every later site↔pad pair. Pass null for a fresh reservation.
        /// </param>
        /// <param name="droppedSiteCount">Number of sites that ended up with no pad at all.</param>
        public static void BuildCityCorePads(
            WorldSitePlan sites,
            CityPrefabRoadNetworkBuilder builder,
            LandformField landforms,
            LandformProfile landformProfile,
            float pruneMargin,
            HydrologyPlan hydrology,
            float hydrologySetbackMeters,
            List<CityFlattenPad> pads,
            IReadOnlyList<CityFlattenPad> reservedPads,
            out int droppedSiteCount)
        {
            pads.Clear();
            droppedSiteCount = 0;
            if (sites?.CitySites == null || sites.CitySites.Count == 0)
                return;

            var margin = FlatMarginMeters(landformProfile);
            var slopeReach = PlateauSlopeMeters(landformProfile);
            var template = builder != null ? builder.Layout : null;
            var regionSeed = builder != null ? builder.ResolveRegionSeed() : 12345;

            for (var i = 0; i < sites.CitySites.Count; i++)
            {
                var site = sites.CitySites[i];
                if (site == null)
                    continue;

                // The reserved plateau is the ALREADY-CARVED flat: erosion froze it against its core mask and
                // hydrology solved over it, so it is the terrain the city must be built on. Keep it verbatim.
                // Re-deriving the arterial rect from the site centre instead lets the pad slide off the
                // carved ground whenever the centre moved after reservation (region EnsureSpacedSites /
                // ConstrainSitesToScatterZone, or the site rerolls in Select City Sites) — the pad ends up
                // beside its own flat instead of on it.
                var reservedOffset = ResolveReservedOffset(reservedPads, site, i);
                if (reservedOffset >= 0)
                {
                    var reservedPad = reservedPads[reservedOffset];
                    if (reservedPad != null && !IsPlateauDegenerate(reservedPad.PlateauBoundsXZ))
                    {
                        CarryReservedPadForward(reservedPad, site, i, pruneMargin, landforms, pads);
                        continue;
                    }
                }

                if (!TryResolveCityPadPlateau(template, site, regionSeed, i, margin, out var plateau))
                {
                    droppedSiteCount++;
                    continue;
                }

                // A site with no reserved footprint is a brand-new candidate, so the conservative post-carve
                // hydrology setback still applies to it.
                if (OverlapsHydrologySetback(landforms, hydrology, plateau, hydrologySetbackMeters))
                {
                    droppedSiteCount++;
                    continue;
                }

                var padY = landforms != null
                    ? LandformFieldSampling.SampleBilinear(landforms, site.CenterXZ.x, site.CenterXZ.y)
                    : site.PadHeightWorldY;

                var pad = new CityFlattenPad(plateau, padY, falloffMeters: slopeReach)
                {
                    HydrologyPruneMarginMeters = pruneMargin,
                    IsCoastal = site.IsCoastal,
                    SeawardNormalXZ = site.SeawardNormalXZ,
                    CoastExposure01 = site.CoastExposure01,
                    FalloffMetersSeaward = slopeReach
                };
                CityPadLookup.BindSite(pad, site, i);
                if (site.HasHighwayEntry)
                {
                    pad.HasHighwayEntry = true;
                    pad.HighwayEntryXZ = site.HighwayEntryXZ;
                    pad.HighwayEntryHeightWorldY = site.HighwayEntryHeightWorldY;
                }

                pads.Add(pad);
            }
        }

        /// <summary>A plateau with no usable area cannot anchor a city.</summary>
        public static bool IsPlateauDegenerate(Rect plateau) =>
            !(plateau.width > 1f) || !(plateau.height > 1f);

        /// <summary>
        ///     Carries an already-carved pad forward onto the new pad list, keeping its exact plateau and
        ///     height so the city lands on the terrain that was frozen for it.
        /// </summary>
        /// <remarks>
        ///     This deliberately does <b>not</b> move the site. Nothing relocates a city off its reserved pad
        ///     any more (<c>ImproveHighwayConnectivity</c> refuses to reroll one), so re-pinning the site here
        ///     would be undoing a move that never happened — and if one ever did happen again, silently
        ///     dragging the city back would hide it instead of failing. See
        ///     <see cref="MeasureReservedPadDrift"/>, which <c>ApplyCityPads</c> now uses to detect exactly
        ///     that.
        /// </remarks>
        private static void CarryReservedPadForward(
            CityFlattenPad reservedPad,
            WorldCitySite site,
            int siteIndex,
            float pruneMargin,
            LandformField landforms,
            List<CityFlattenPad> pads)
        {
            reservedPad.HydrologyPruneMarginMeters = pruneMargin;
            // Pads keep the natural relief now, so the pad/site height is the ground at its centre,
            // not the height an earlier flatten pass left behind.
            reservedPad.TargetHeightWorldY = landforms != null
                ? LandformFieldSampling.SampleBilinear(landforms, site.CenterXZ.x, site.CenterXZ.y)
                : Mathf.Max(reservedPad.TargetHeightWorldY, site.PadHeightWorldY);
            reservedPad.IsCoastal = site.IsCoastal;
            reservedPad.SeawardNormalXZ = site.SeawardNormalXZ;
            reservedPad.CoastExposure01 = site.CoastExposure01;
            reservedPad.Reconciled = true;
            CityPadLookup.BindSite(reservedPad, site, siteIndex);

            if (site.HasHighwayEntry)
            {
                reservedPad.HasHighwayEntry = true;
                reservedPad.HighwayEntryXZ = site.HighwayEntryXZ;
                reservedPad.HighwayEntryHeightWorldY = site.HighwayEntryHeightWorldY;
            }

            pads.Add(reservedPad);
        }

        /// <summary>
        ///     Returns the offset of <paramref name="site"/>'s reserved pad inside the reserved list
        ///     (so callers can carry the already-carved plateau forward), or -1 when it has none.
        /// </summary>
        /// <param name="siteIndex">Index of the site in its own list, used only for legacy pads.</param>
        public static int ResolveReservedOffset(
            IReadOnlyList<CityFlattenPad> reservedPads,
            WorldCitySite site,
            int siteIndex = -1)
        {
            if (reservedPads == null || reservedPads.Count == 0 || site == null)
                return -1;

            if (site.StableId != 0UL)
            {
                for (var i = 0; i < reservedPads.Count; i++)
                {
                    var pad = reservedPads[i];
                    if (pad != null && pad.SiteStableId == site.StableId)
                        return i;
                }
            }

            // Legacy lists predate pad identity (a pad list persisted before SiteIndex/SiteStableId existed,
            // or hand-built by a test). They were index-parallel by construction, so a positional lookup is
            // the only option — but it is used ONLY when no pad in the list carries identity at all, so a
            // modern list can never silently fall back to a shifted pairing.
            if (HasAnyPadIdentity(reservedPads) || siteIndex < 0 || siteIndex >= reservedPads.Count)
                return -1;

            return reservedPads[siteIndex] != null ? siteIndex : -1;
        }

        private static bool HasAnyPadIdentity(IReadOnlyList<CityFlattenPad> pads)
        {
            for (var i = 0; i < pads.Count; i++)
            {
                if (pads[i] != null && pads[i].HasSite)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     How far each city site has drifted from the centre of its own reserved pad, plus how many
        ///     sites no longer match any reserved pad at all.
        /// </summary>
        /// <remarks>
        ///     A reserved pad is carved terrain: erosion froze it and hydrology solved over it. Any stage that
        ///     moves a site after reservation is moving the city off the ground built for it, so this is the
        ///     measurement that tells you a stage is doing that — call it before and after a stage to find the
        ///     culprit instead of compensating for it downstream.
        /// </remarks>
        public static void MeasureReservedPadDrift(
            IReadOnlyList<WorldCitySite> sites,
            IReadOnlyList<CityFlattenPad> pads,
            out int matched,
            out int unmatched,
            out float worstDriftMeters,
            out int worstSiteIndex)
        {
            matched = 0;
            unmatched = 0;
            worstDriftMeters = 0f;
            worstSiteIndex = -1;
            if (sites == null)
                return;

            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;

                var offset = ResolveReservedOffset(pads, site, i);
                if (offset < 0 || pads[offset] == null)
                {
                    unmatched++;
                    continue;
                }

                matched++;
                var drift = Vector2.Distance(site.CenterXZ, pads[offset].CenterXZ);
                if (drift <= worstDriftMeters)
                    continue;

                worstDriftMeters = drift;
                worstSiteIndex = i;
            }
        }

        private static bool OverlapsHydrologySetback(
            LandformField field,
            HydrologyPlan hydrology,
            Rect plateau,
            float setbackMeters)
        {
            if (field == null || hydrology == null || setbackMeters <= 0f)
                return false;
            if (hydrology.Width != field.Width || hydrology.Height != field.Height)
                return false;

            var expanded = Rect.MinMaxRect(
                plateau.xMin - setbackMeters,
                plateau.yMin - setbackMeters,
                plateau.xMax + setbackMeters,
                plateau.yMax + setbackMeters);
            var x0 = Mathf.Max(0, Mathf.FloorToInt((expanded.xMin - field.OriginXZ.x) / field.CellSize));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((expanded.xMax - field.OriginXZ.x) / field.CellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((expanded.yMin - field.OriginXZ.y) / field.CellSize));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((expanded.yMax - field.OriginXZ.y) / field.CellSize));
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var water = hydrology.WaterClass[hydrology.Index(x, z)];
                    if (water == WorldWaterClass.River || water == WorldWaterClass.Lake)
                        return true;
                }
            }

            return false;
        }

        public static void BuildArterialCorePads(
            WorldSitePlan sites,
            CityPrefabRoadNetworkBuilder builder,
            LandformField landforms,
            LandformProfile landformProfile,
            float pruneMargin,
            List<CityFlattenPad> pads) =>
            BuildCityCorePads(sites, builder, landforms, landformProfile, pruneMargin, pads);

        /// <summary>
        ///     Arterial-core plateau: the ring bounds plus the flat margin.
        /// </summary>
        /// <remarks>
        ///     This is the <b>highway anchor</b> plateau, not the pad plateau. A highway must terminate on the
        ///     ring edge, which is inside the city footprint — see
        ///     <see cref="InterCityHighwayPlanner.ResolvePlateauRect"/> and
        ///     `InterCityHighwayPlannerTests.ResolveSiteAnchor_UsesPlateauNotFullHalfWidth`. The pad itself is
        ///     sized to the full footprint by <see cref="TryResolveCityPadPlateau"/>.
        /// </remarks>
        public static bool TryResolveArterialCorePlateau(
            CityMathRoadLayout template,
            WorldCitySite site,
            int regionSeed,
            int siteIndex,
            float flatMarginMeters,
            out Rect plateau)
        {
            plateau = default;
            if (site == null)
                return false;

            if (template != null)
            {
                var hub = MakeHubSite(site);
                var seed = CityRegionSiteLayoutUtility.ResolveSiteSeed(hub, regionSeed, siteIndex);
                if (CityRegionSiteLayoutUtility.TryResolveArterialPadBounds(
                        template, hub, seed, flatMarginMeters,
                        out _, out var outer) &&
                    outer.width > 0f && outer.height > 0f)
                {
                    plateau = outer;
                    return true;
                }
            }

            var halfW = Mathf.Max(40f, site.HalfWidthMeters * 0.55f);
            var halfD = Mathf.Max(40f, site.HalfDepthMeters * 0.55f);
            var m = Mathf.Max(0f, flatMarginMeters);
            plateau = Rect.MinMaxRect(
                site.CenterXZ.x - halfW - m,
                site.CenterXZ.y - halfD - m,
                site.CenterXZ.x + halfW + m,
                site.CenterXZ.y + halfD + m);
            return plateau.width > 0f && plateau.height > 0f;
        }

        /// <summary>
        ///     Resolves the plateau a <b>city pad</b> is carved to: the city's full terrain footprint plus the
        ///     flat margin.
        /// </summary>
        /// <remarks>
        ///     Deliberately the footprint and <b>not</b> the arterial ring. The ring is the loop road inside
        ///     the city — a street-layout feature that is smaller than the city — so sizing the carved flat to
        ///     it left the outer city on unflattened ground (measured: pads 1194x1154 under a 1520x1320 city,
        ///     a 239 m shortfall on a metropolis and 26 m on a small town, a consistent ~1.32x ratio).
        ///     Highway anchors keep using the ring (<see cref="TryResolveArterialCorePlateau"/> via
        ///     <see cref="InterCityHighwayPlanner.ResolvePlateauRect"/>) so a highway still terminates at the
        ///     ring edge rather than out on the footprint.
        ///     <para>
        ///         Note this enlarges the pad, and the pad is also the erosion-freeze mask and the hydrology
        ///         exclusion — so the world's rivers/lakes shift when this changes. That is expected: the city
        ///         now reserves the ground it actually occupies.
        ///     </para>
        /// </remarks>
        public static bool TryResolveCityPadPlateau(
            CityMathRoadLayout template,
            WorldCitySite site,
            int regionSeed,
            int siteIndex,
            float flatMarginMeters,
            out Rect plateau)
        {
            plateau = default;
            if (site == null)
                return false;

            var margin = Mathf.Max(0f, flatMarginMeters);
            if (template != null)
            {
                var hub = MakeHubSite(site);
                var seed = CityRegionSiteLayoutUtility.ResolveSiteSeed(hub, regionSeed, siteIndex);
                if (CityRegionSiteLayoutUtility.TryResolveCityFootprintBounds(
                        template, hub, seed, out var footprint) &&
                    footprint.width > 0f && footprint.height > 0f)
                {
                    plateau = Rect.MinMaxRect(
                        footprint.xMin - margin,
                        footprint.yMin - margin,
                        footprint.xMax + margin,
                        footprint.yMax + margin);
                    return true;
                }
            }

            var halfW = Mathf.Max(40f, site.HalfWidthMeters);
            var halfD = Mathf.Max(40f, site.HalfDepthMeters);
            plateau = Rect.MinMaxRect(
                site.CenterXZ.x - halfW - margin,
                site.CenterXZ.y - halfD - margin,
                site.CenterXZ.x + halfW + margin,
                site.CenterXZ.y + halfD + margin);
            return plateau.width > 0f && plateau.height > 0f;
        }

        private static CityHubSite MakeHubSite(WorldCitySite site) => new CityHubSite
        {
            centerXZ = site.CenterXZ,
            halfWidthMeters = site.HalfWidthMeters,
            halfDepthMeters = site.HalfDepthMeters,
            layoutSeed = site.LayoutSeed,
            generateArterialRing = true,
            generateStreetGrid = true,
            generateHighwayExits = true
        };

        /// <summary>
        ///     Arterial-core plateau (ring bounds + flat margin). Used for highway anchors; the pad itself
        ///     uses <see cref="TryResolveCityPadPlateau"/>.
        /// </summary>
        public static bool TryResolveCorePlateau(
            CityMathRoadLayout template,
            WorldCitySite site,
            int regionSeed,
            int siteIndex,
            float flatMarginMeters,
            out Rect plateau) =>
            TryResolveArterialCorePlateau(template, site, regionSeed, siteIndex, flatMarginMeters, out plateau);

        public static bool TryResolveCorePlateau(
            WorldCitySite site,
            float flatMarginMeters,
            out Rect plateau) =>
            TryResolveArterialCorePlateau(null, site, 0, 0, flatMarginMeters, out plateau);

        internal static void WorldToCellRect(
            LandformField field,
            Rect bounds,
            out int x0,
            out int x1,
            out int z0,
            out int z1)
        {
            x0 = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize));
            x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize));
            z0 = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize));
            z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize));
        }
    }
}
