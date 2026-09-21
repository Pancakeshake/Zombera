// RiverWaterLiveProbe.CrossSection.cs
//
// The cross-section half of the river-water live probe: what the BAKED terrain does laterally away from a
// river, station by station.
//
// WHY IT READS BAKED TERRAIN AND NOT THE FIELD. The field is a 15 m planning raster; the heightmap the player
// walks on is resampled from it at ~1.95 m and then reshaped by InlandWaterHeightmapOverlay. A shoulder that
// is smooth in the field can still bake as a staircase, and a bank that is continuous in the field can still
// bake as a wall - both because of the resample, not because of the carve. So every number here comes from
// Terrain heightmaps.
//
// WHY IT IS BOUNDED. The slice is a few hundred terrain reads per station, and a 383-control course would be
// hundreds of thousands. Stations, samples per side and reads per run are all capped and the cap is REPORTED, so
// an exhausted budget can never be read as a clean measurement.

using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor.CityPipeline
{
    public static partial class RiverWaterLiveProbe
    {
        /// <summary>River controls whose baked cross-section is sliced. Every third control until this cap.</summary>
        private const int MaxCrossSectionStations = 240;

        /// <summary>Samples per side of a station, at the terrain's own heightmap spacing.</summary>
        private const int CrossSectionSamplesPerSide = 64;

        /// <summary>
        ///     Rise between two ADJACENT heightmap samples that counts as a facet rather than a slope.
        /// </summary>
        /// <remarks>
        ///     At the ~1.95 m sample spacing a 12 degree bank rises 0.41 m per sample and a 45 degree one rises
        ///     1.95 m, so a metre is comfortably above any slope the tuning asset allows and well below the
        ///     several-metre step a vertical wall produces. It is a counting threshold, not a gate.
        /// </remarks>
        private const float FacetStepMeters = 1f;

        private static void AppendCrossSections(
            StringBuilder text,
            WorldBuilderService service,
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile)
        {
            text.Append("\n--- baked cross-sections (dry-bank slope, facets, depth) ---\n");

            var catalog = service.TileCatalog;
            var session = service.Session;
            var footprint = plan.FootprintPlan;
            if (catalog == null || footprint?.Features == null)
            {
                text.Append("skipped: no tile catalog, session or footprint\n");
                return;
            }

            var tuning = profile.RiverCarveTuning;
            var fit = footprint.ShoulderFit;
            text.Append("shoulderFloorMeters=")
                .Append((tuning != null ? tuning.BankShoulderMeters : profile.CarveShoulderWidthMeters)
                    .ToString("F1", CultureInfo.InvariantCulture))
                .Append(" shoulderCeilingMeters=")
                .Append((tuning != null ? tuning.MaxBankShoulderMeters : 0f).ToString("F1", CultureInfo.InvariantCulture))
                .Append(" slopeLimitDegrees=")
                .Append((tuning != null ? tuning.MaxBankSlopeDegrees : 0f).ToString("F1", CultureInfo.InvariantCulture))
                .Append('\n');
            text.Append("shoulderFit widest=").Append(fit.WidestMeters.ToString("F2", CultureInfo.InvariantCulture))
                .Append("m cappedControls=").Append(fit.Capped).Append('/').Append(fit.Controls)
                .Append('\n');

            var step = ResolveHeightmapSpacing(session, service.Profile?.TerrainGrid);
            var stations = 0;
            var trimmed = false;
            var facets = 0;
            var samples = 0;
            var worstSlope = 0f;
            var worstSlopeAt = "(none)";
            var worstFacet = 0f;
            var worstFacetAt = "(none)";
            var worstShoulderDrop = 0f;
            var worstShoulderDropAt = "(none)";
            var minClearance = float.PositiveInfinity;
            var minClearanceAt = "(none)";
            var dryOutsideRibbon = 0;
            var wetOutsideRibbon = 0;

            var features = footprint.Features;
            for (var f = 0; f < features.Count && !trimmed; f++)
            {
                var feature = features[f];
                var points = feature?.Points;
                if (feature == null || !feature.IsRiver || points == null || points.Count < 3)
                    continue;

                for (var p = 1; p < points.Count - 1 && !trimmed; p += 3)
                {
                    if (stations >= MaxCrossSectionStations)
                    {
                        trimmed = true;
                        break;
                    }

                    stations++;
                    var point = points[p];
                    var section = RiverCrossSection.At(point, profile, step, true);
                    if (section.IsDegenerate)
                        continue;

                    var normal = InlandWaterFootprintPlan.ResolveBankDirection(points, p);
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var reached = SliceBakedBank(
                            catalog, session, point, section, normal * side, step, profile,
                            ref samples, ref facets, ref dryOutsideRibbon, ref wetOutsideRibbon,
                            ref minClearance, ref minClearanceAt,
                            out var slope, out var facet, out var shoulderDrop);

                        if (!reached)
                            continue;

                        if (slope > worstSlope)
                        {
                            worstSlope = slope;
                            worstSlopeAt = DescribeStation(point);
                        }

                        if (facet > worstFacet)
                        {
                            worstFacet = facet;
                            worstFacetAt = DescribeStation(point);
                        }

                        if (shoulderDrop > worstShoulderDrop)
                        {
                            worstShoulderDrop = shoulderDrop;
                            worstShoulderDropAt = DescribeStation(point);
                        }
                    }
                }
            }

            text.Append("stations=").Append(stations).Append(" trimmedByBudget=").Append(trimmed)
                .Append(" terrainSamples=").Append(samples)
                .Append(" heightmapSpacingMeters=").Append(step.ToString("F2", CultureInfo.InvariantCulture))
                .Append('\n');
            text.Append("worstDryBankSlopeDeg=").Append(worstSlope.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" at ").Append(worstSlopeAt).Append('\n');
            text.Append("worstAdjacentRiseMeters=").Append(worstFacet.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" at ").Append(worstFacetAt).Append('\n');
            text.Append("facetSteps=").Append(facets).Append('/').Append(samples)
                .Append(" (adjacent-sample rise above ").Append(FacetStepMeters.ToString("F1", CultureInfo.InvariantCulture))
                .Append("m; a smooth 12 degree bank is ")
                .Append((step * Mathf.Tan(12f * Mathf.Deg2Rad)).ToString("F2", CultureInfo.InvariantCulture))
                .Append("m)\n");
            text.Append("worstShoulderDropMeters=")
                .Append(worstShoulderDrop.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" at ").Append(worstShoulderDropAt).Append('\n');
            text.Append("minBedClearanceMeters=")
                .Append(float.IsPositiveInfinity(minClearance)
                    ? "(none)"
                    : minClearance.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" at ").Append(minClearanceAt).Append('\n');
            text.Append("terrainBelowSurfaceOutsideRibbon dry=").Append(dryOutsideRibbon)
                .Append(" wet=").Append(wetOutsideRibbon)
                .Append(" (dry is ground the water plane would stand proud of)\n");
        }

        /// <summary>
        ///     Walks one side of a station along the baked terrain and accumulates its metrics.
        /// </summary>
        /// <remarks>
        ///     Everything is measured along the <c>ResolveBankDirection</c> normal the carve and the perimeter gate
        ///     share, so a reported slope describes the same ground those two act on. The walk stops at
        ///     <c>BankRadius</c>: past it the cross-section has no opinion and untouched terrain must read as
        ///     untouched.
        /// </remarks>
        private static bool SliceBakedBank(
            WorldTileCatalog catalog,
            WorldMapSession session,
            InlandWaterFootprintPlan.Point point,
            in RiverCrossSection section,
            Vector2 direction,
            float step,
            HydrologyProfile profile,
            ref int samples,
            ref int facets,
            ref int dryOutsideRibbon,
            ref int wetOutsideRibbon,
            ref float minClearance,
            ref string minClearanceAt,
            out float worstSlope,
            out float worstFacet,
            out float shoulderDrop)
        {
            worstSlope = 0f;
            worstFacet = 0f;
            shoulderDrop = 0f;

            var lookback = Mathf.Max(step, 0.01f);
            var previous = float.NaN;
            var previousDistance = 0f;
            var deepest = float.PositiveInfinity;
            var outerGround = float.NaN;
            // One sample of margin past the edge, so the outermost band is still measured against terrain.
            var reach = section.BankRadius + step;
            var count = Mathf.Min(CrossSectionSamplesPerSide, Mathf.CeilToInt(reach / lookback));
            if (count < 2)
                return false;

            for (var i = 0; i <= count; i++)
            {
                var distance = i * reach / count;
                var at = point.CenterXZ + direction * distance;
                var height = ReadTerrainWorldY(catalog, session, at);
                if (float.IsNaN(height))
                    return false;

                samples++;
                if (distance <= section.BedRadius)
                    deepest = Mathf.Min(deepest, height);

                if (i > 0)
                {
                    var rise = Mathf.Abs(height - previous);
                    worstFacet = Mathf.Max(worstFacet, rise);
                    if (rise > FacetStepMeters)
                        facets++;

                    if (distance > section.ConcealedRadius)
                    {
                        var slope = Mathf.Atan(rise / Mathf.Max(0.01f, distance - previousDistance)) * Mathf.Rad2Deg;
                        worstSlope = Mathf.Max(worstSlope, slope);
                    }
                }

                if (distance <= section.ConcealedRadius)
                    outerGround = height;

                if (distance > section.ConcealedRadius)
                {
                    if (height < section.SurfaceWorldY)
                        dryOutsideRibbon++;
                    else
                        wetOutsideRibbon++;
                }

                previous = height;
                previousDistance = distance;
            }

            if (!float.IsPositiveInfinity(deepest) && deepest < minClearance)
            {
                minClearance = section.SurfaceWorldY - deepest;
                minClearanceAt = DescribeStation(point) + " side=" + (direction.x >= 0f ? "+" : "-");
            }

            // What the shoulder has to carry: the bank crest down to the ground it merges into.
            if (!float.IsNaN(outerGround))
            {
                var crest = section.SurfaceWorldY + section.Freeboard;
                shoulderDrop = Mathf.Abs(crest - outerGround);
            }

            return true;
        }

        private static string DescribeStation(InlandWaterFootprintPlan.Point point) =>
            "(" + point.CenterXZ.x.ToString("F0", CultureInfo.InvariantCulture) + "," +
            point.CenterXZ.y.ToString("F0", CultureInfo.InvariantCulture) + ")" +
            " surface=" + point.SurfaceWorldY.ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>Heightmap sample spacing, derived the way the carve stage derives it.</summary>
        private static float ResolveHeightmapSpacing(WorldMapSession session, TerrainGridProfile grid)
        {
            var resolution = grid != null ? grid.HeightmapResolution : 513;
            var tileSize = session.TileSizeMeters;
            if (resolution < 2 || tileSize <= 0f)
                return 1.95f;
            return tileSize / (resolution - 1);
        }
    }
}
