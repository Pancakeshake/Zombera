using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Per-cell landform compose: shelf + partitioned hills + residual mountains + orogen.</summary>
    public static partial class LandformGenerator
    {
        private const float MainlandFullThreshold = 0.999f;
        private const float GateEpsilon = 1e-4f;

        private static float EvaluateCell(float worldX, float worldZ, in LandformComposeArgs args)
        {
            var noises = args.Noises;
            var profile = args.Profile;
            var scales = args.Scales;
            var octaves = args.Octaves;
            var bounds = args.Bounds;
            var boundaryLayout = args.BoundaryLayout;

            var continental01 = noises.Continental.Fbm(worldX * scales.InvC, worldZ * scales.InvC, octaves.Cont);
            // Mainland from continentalness; islands/archipelagos from shorter ridged noise outside mainland.
            var mainlandMask = Mathf.SmoothStep(
                profile.MainlandMaskLo,
                profile.MainlandMaskHi,
                continental01);
            var islandMask = 0f;
            if (mainlandMask < MainlandFullThreshold)
            {
                var invIslandScale = 1f / profile.IslandNoiseScaleMeters;
                var invArchScale = 1f / profile.ArchipelagoNoiseScaleMeters;
                var islandRidge = noises.Mountains.Ridged(worldX * invIslandScale, worldZ * invIslandScale, 3);
                var archRidge = noises.Mountains.Ridged(
                    worldX * invArchScale + 11.3f,
                    worldZ * invArchScale - 5.7f,
                    2);
                var islandGate = Mathf.SmoothStep(
                    profile.IslandPeakThreshold,
                    Mathf.Min(0.98f, profile.IslandPeakThreshold + 0.14f),
                    islandRidge);
                var archGate = Mathf.SmoothStep(
                    profile.ArchipelagoPeakThreshold,
                    Mathf.Min(0.98f, profile.ArchipelagoPeakThreshold + 0.12f),
                    archRidge);
                islandMask = Mathf.Max(islandGate, archGate * 0.85f) * (1f - mainlandMask);
            }

            var landMask = Mathf.Max(mainlandMask, islandMask);
            var continentalHeight = (continental01 - 0.5f) * 2f * profile.ContinentalnessAmplitude;
            // Lift island pads a bit so they clear sea even in wet continental noise.
            continentalHeight += islandMask * Mathf.Max(12f, profile.HillsAmplitude * 0.35f);
            // Pull the base land down toward an ocean edge so the landmass crosses sea level on a
            // noise-driven contour. Without it the raw height is dry land right to the map edge and the
            // ocean is purely a coast-profile artefact - a rectangle by construction.
            continentalHeight -= EvaluateOceanMarginDepression(worldX, worldZ, in args);

            noises.Warp.WarpCoordinates(
                worldX,
                worldZ,
                profile.DomainWarpAmplitude,
                profile.DomainWarpScale,
                out var warpedX,
                out var warpedZ);

            var interiorMask = InteriorLandformRelief.EvaluateInteriorMask(
                worldX,
                worldZ,
                bounds,
                boundaryLayout,
                profile.InteriorReliefInsetMeters,
                profile.OceanKeepOutMeters,
                profile.EdgeBarrierDepthMeters);

            // Orogen spines are authored in world XZ; residual hills/detail use warped coords.
            // Do not let continental landMask alone suppress interior orogens (can be "wet" inland).
            var orogenLandMask = Mathf.Max(landMask, interiorMask);
            var orogen = InteriorLandformRelief.Sample(new InteriorLandformRelief.OrogenComposeSampleArgs(
                worldX,
                worldZ,
                in profile,
                args.InteriorRanges,
                noises.InteriorRidge,
                noises.Rolling,
                new InteriorLandformRelief.OrogenComposeMasks(
                    orogenLandMask, interiorMask, args.FastLandforms)));

            var structureGate = Mathf.Max(orogen.OrogenMask, orogen.FoothillMask * 0.85f);
            var hillOnly = 1f - structureGate;
            var hillsBoost = Mathf.Lerp(1f, profile.InteriorHillsMultiplier, interiorMask * hillOnly);

            var hillsHeight = 0f;
            var hillsGate = landMask * hillsBoost * hillOnly;
            if (hillsGate > GateEpsilon)
            {
                var hill01 = noises.Hills.Fbm(warpedX * scales.InvH, warpedZ * scales.InvH, octaves.Hill);
                var hillRidge = noises.Hills.Ridged(
                    warpedX * scales.InvHRidged,
                    warpedZ * scales.InvHRidged,
                    octaves.HillRidge);
                hillsHeight = (hill01 - 0.5f) * 2f * profile.HillsAmplitude * hillsGate;
                hillsHeight += hillRidge * profile.HillsAmplitude * 0.45f * hillsGate;
            }

            var residualAmp = args.UseOrogenAuthority
                ? Mathf.Max(0f, profile.ResidualMountainAmplitudeMeters)
                : profile.MountainAmplitude;
            var residualGate = args.UseOrogenAuthority
                ? (1f - orogen.OrogenMask) * landMask
                : landMask * profile.EvaluateMountainMask(continental01);
            // FBM on foothills; ridged only where residual gate is open and foothill is low.
            var foothillSoft = 1f - orogen.FoothillMask;
            var mountainHeight = 0f;
            if (residualAmp > GateEpsilon && residualGate * foothillSoft > GateEpsilon)
            {
                var ridge = noises.Mountains.Ridged(
                    warpedX * scales.InvM,
                    warpedZ * scales.InvM,
                    octaves.Mountain);
                var ridgeFine = noises.Mountains.Ridged(
                    warpedX * scales.InvMRidged,
                    warpedZ * scales.InvMRidged,
                    octaves.MountainFine);
                mountainHeight = (ridge * 0.55f + ridgeFine * 0.25f) *
                                 residualAmp * residualGate * foothillSoft;
            }

            if (orogen.FoothillMask > 0.01f && args.UseOrogenAuthority)
            {
                var softDetail = noises.Mountains.Fbm(warpedX * scales.InvM, warpedZ * scales.InvM, 2);
                mountainHeight += (softDetail - 0.5f) * 2f *
                                  profile.MicroDetailAmplitudeMeters *
                                  orogen.FoothillMask *
                                  landMask;
            }

            var micro = 0f;
            if (args.UseOrogenAuthority &&
                profile.MicroDetailAmplitudeMeters > 0.01f &&
                orogen.OrogenMask > 0.05f)
            {
                var microN = noises.Mountains.Fbm(
                    warpedX * scales.InvMRidged,
                    warpedZ * scales.InvMRidged,
                    2);
                micro = (microN - 0.5f) * 2f * profile.MicroDetailAmplitudeMeters * orogen.OrogenMask * 0.35f;
            }

            var plains = args.PlainsBias * profile.HillsAmplitude * 0.25f * landMask * hillOnly;
            var raw = args.SeaLevel + continentalHeight + plains + hillsHeight + mountainHeight +
                      orogen.Height + micro;

            // Wet compose cells settle toward a shallow seafloor shelf (edge trenches still carve deeper).
            if (landMask < 0.35f && islandMask < 0.05f)
            {
                var seafloor = args.SeaLevel - Mathf.Lerp(8f, 36f, 1f - landMask);
                raw = Mathf.Lerp(raw, seafloor, 1f - landMask);
            }

            raw = IslandShoreUtility.ApplyIslandShore(
                raw,
                args.SeaLevel,
                landMask,
                islandMask,
                mainlandMask,
                profile.OceanBeachWidthMeters,
                profile.OceanBeachMaxElevationMeters,
                worldX,
                worldZ,
                profile.OceanShelfReefNoiseScaleMeters,
                profile.OceanShelfReefNoiseAmplitudeMeters,
                profile.OceanShelfReefCoverage,
                noises.Barrier);

            if (boundaryLayout.North == WorldMapBoundaryKind.Mountains)
            {
                var northDist = bounds.yMax - worldZ;
                var foothillDepth = profile.EdgeBarrierDepthMeters * 3f;
                if (northDist < foothillDepth)
                {
                    var foothillT = 1f - Mathf.Clamp01(northDist / foothillDepth);
                    foothillT = foothillT * foothillT * (3f - 2f * foothillT);
                    raw += foothillT * profile.EdgeBarrierPeakMeters * 0.32f;
                }
            }

            return ApplyCoastsAndBarriers(
                ApplyCoveFlood(raw, worldX, worldZ, landMask, in args), worldX, worldZ, landMask, in args);
        }

        /// <summary>
        ///     Floods low ground near an ocean edge below sea level, so water intrudes INTO the land and makes
        ///     bays and coves.
        ///     <para>
        ///     WHY NOT THE MARGIN DEPRESSION: that multiplies an edge fade, so it TRANSLATES the sea-level
        ///     contour. Measured twice - a 900 m depression octave, and raising the modulation spread from 0.45
        ///     to 0.55 - neither changed the bay/headland count (37 vs 36 at 300 m; 24 vs 20 at 1200 m), because
        ///     moving a contour does not articulate it. This instead goes below sea level only where a
        ///     cove-scale noise is NEGATIVE, which is non-monotone in edge distance and so changes the
        ///     contour's topology.
        ///     </para>
        ///     <para>
        ///     Gated on the ground already being low (<c>lowGround</c> fades out <see cref="CoveFloodBandMeters"/>
        ///     above sea level), so it floods a hollow rather than excavating a hill - the same principle the
        ///     coast re-assert uses to decide what counts as authored shore.
        ///     </para>
        /// </summary>
        private static float ApplyCoveFlood(
            float raw, float worldX, float worldZ, float landMask, in LandformComposeArgs args)
        {
            var profile = args.Profile;
            if (profile.OceanCoveFloodDepthMeters <= 0f)
                return raw;

            WorldMapBoundaryUtility.TryGetNearestEdgeSide(
                worldX, worldZ, args.Bounds, out var side, out var edgeDistance);
            if (args.BoundaryLayout.Get(side) != WorldMapBoundaryKind.Ocean)
                return raw;

            var fade = 1f - Mathf.Clamp01(edgeDistance / Mathf.Max(1f, profile.EdgeBarrierDepthMeters));
            if (fade <= 0.0001f)
                return raw;

            var seaLevel = args.SeaLevel;
            var lowGround = 1f - Mathf.Clamp01((raw - seaLevel) / CoveFloodBandMeters);
            if (lowGround <= 0.0001f)
                return raw;

            var scale = Mathf.Max(200f, profile.IslandNoiseScaleMeters * CoveFloodScaleFraction);
            var unit = (args.Noises.Barrier.Fbm(
                worldX / scale - 47.3f, worldZ / scale + 29.9f, 2) - 0.5f) * 2f;
            if (unit >= 0f)
                return raw;

            var floodTarget = seaLevel -
                              profile.OceanCoveFloodDepthMeters * (-unit) * fade * lowGround;
            return Mathf.Min(raw, floodTarget);
        }

        private static float ApplyCoastsAndBarriers(
            float raw,
            float worldX,
            float worldZ,
            float landMask,
            in LandformComposeArgs args)
        {
            var profile = args.Profile;
            var noises = args.Noises;
            var bounds = args.Bounds;
            var boundaryLayout = args.BoundaryLayout;
            var height = raw;
            var hasWarpedOcean = false;
            var warpedOceanDist = 0f;

            // Nearest-side lookup must precede the warp: the signed displacement is sampled per side.
            WorldMapBoundaryUtility.TryGetNearestEdgeSide(
                worldX,
                worldZ,
                bounds,
                out var nearestSide,
                out var edgeDistance);

            // Shared ocean distance + warp for coast falloff and inland dry floor (same inputs).
            var hasAnyOcean = WorldMapBoundaryUtility.TryGetOceanEdgeDistance(
                worldX, worldZ, bounds, boundaryLayout, out var oceanEdgeDist);
            if (hasAnyOcean)
            {
                var displacement = args.Profile.ResolveOceanCoastDisplacement(in args.Session);
                warpedOceanDist = WorldMapBoundaryUtility.WarpOceanEdgeDistance(
                    oceanEdgeDist,
                    worldX,
                    worldZ,
                    nearestSide,
                    noises.Barrier,
                    in displacement);
                hasWarpedOcean = true;
            }

            // Side-aware coast: only when the nearest edge is ocean (matches prior TryGetSideAware path).
            if (hasWarpedOcean && boundaryLayout.Get(nearestSide) == WorldMapBoundaryKind.Ocean)
            {
                // RE-KEYED TO THE CONTOUR. The distance-keyed coast profile used to OVERWRITE the height, which
                // stamped its shelf/beach bands onto a straight line parallel to the map edge no matter what
                // the landmass did. Taking the minimum instead means:
                //   * where the organic landmass is already sea, its own bathymetry stands -> the shelf and
                //     beach bands follow the real sea-level contour, and their width varies with local slope
                //     (wide on gentle shores, absent on cliffs) exactly as a height-keyed band should;
                //   * where the landmass says land but the cell is inside the outer strip, the profile still
                //     wins, which is what guarantees the geometric map edge stays wet.
                var coastProfile = ApplyOceanCoastHeights(raw, worldX, worldZ, warpedOceanDist, in args);
                height = ClampToAuthoredTrench(
                    Mathf.Min(raw, coastProfile),
                    args.SeaLevel,
                    profile.OceanTrenchDepthMeters);
            }

            if (WorldMapBoundaryUtility.TryGetEdgeBarrier(
                    worldX,
                    worldZ,
                    bounds,
                    profile.EdgeBarrierDepthMeters,
                    boundaryLayout,
                    out var boundaryKind) &&
                boundaryKind == WorldMapBoundaryKind.Mountains)
            {
                height = ApplyMountainEdgeBarrier(
                    height, worldX, worldZ, edgeDistance, nearestSide, in args);
            }

            var composed = ApplyInlandDryFloorToCell(
                height, landMask, hasWarpedOcean, warpedOceanDist, in args);

            // Opt-in row capture: a single static bool read per cell when disabled, and the only reliable
            // way to see what this method actually produced (see LandformComposeDiagnostics).
            LandformComposeDiagnostics.TryRecord(
                worldX, worldZ, raw, landMask, oceanEdgeDist, warpedOceanDist, height, composed);

            // The coast core is AUTHORED data; later stages (measured: CarveWaterFeatures) must not be allowed
            // to dig it away. Gated to the authored beach and its dry shoulder - not the rising inland terrain
            // - so erosion and the carve keep shaping everything above the shore line. No-op unless armed.
            var beachShoulderCeiling = args.SeaLevel + profile.OceanBeachMaxElevationMeters + 2f;
            var shoulderReach =
                profile.OceanCoastStripWidthMeters + profile.CoastFalloffWidthMeters * 0.5f;
            if (hasWarpedOcean &&
                boundaryLayout.Get(nearestSide) == WorldMapBoundaryKind.Ocean &&
                composed <= beachShoulderCeiling &&
                warpedOceanDist <= shoulderReach)
            {
                LandformOceanCoastAssertion.Record(worldX, worldZ, composed);
            }

            return composed;
        }

        /// <summary>
        ///     How far above sea level ground still counts as floodable low ground.
        /// </summary>
        /// <remarks>
        ///     80, not 30. Measured: the compose dump shows raw coastal land sitting at ~45 m, so a 30 m band
        ///     resolved <c>lowGround</c> to exactly 0 across the shore and the flood never fired - the run
        ///     changed nothing measurable (inflections 74 -> 75 at 300 m). The band has to exceed the coastal
        ///     land height or the gate excludes all of it.
        /// </remarks>
        private const float CoveFloodBandMeters = 80f;

        /// <summary>Cove-flood noise wavelength, as a fraction of the island noise scale (~933 m on Large).</summary>
        private const float CoveFloodScaleFraction = 0.3333f;

        /// <summary>Peak +/- modulation of the authored depression, as a fraction of it.</summary>
        /// <remarks>
        ///     Measured at 0.45 vs 0.55: 0.55 raised waviness slightly (1019 -> 1032 m) but REDUCED
        ///     bay/headland pairs at the 1200 m scale (24 -> 20), so 0.45 is the better coves value. Neither
        ///     value moves the 300 m count (37 vs 36). The margin depression translates the sea-level contour
        ///     rather than articulating it, so it is not the lever for coves.
        /// </remarks>
        private const float MarginModulationSpread = 0.45f;

        /// <summary>
        ///     Base-land depression toward an ocean map edge, modulated by landmass-scale noise.
        ///     <para>
        ///     The noise modulation is the whole point: a depression that is a pure function of edge distance
        ///     would just push the same rectangle a little further in. Varying it by +/-45% around the
        ///     authored peak makes the sea-level crossing wander, which is what produces bays, peninsulas and
        ///     offshore islets instead of a wobbling straight line.
        ///     </para>
        ///     <para>
        ///     The outer coast strip is deliberately left to <c>EvaluateOceanCoastHeight</c>, which still
        ///     guarantees the geometric map edge is wet; this only changes what happens inland of it.
        ///     </para>
        /// </summary>
        private static float EvaluateOceanMarginDepression(            float worldX, float worldZ, in LandformComposeArgs args)
        {
            var profile = args.Profile;
            if (profile.OceanMarginDepressionMeters <= 0f)
                return 0f;

            WorldMapBoundaryUtility.TryGetNearestEdgeSide(
                worldX, worldZ, args.Bounds, out var side, out var edgeDistance);
            if (args.BoundaryLayout.Get(side) != WorldMapBoundaryKind.Ocean)
                return 0f;

            var reach = Mathf.Max(1f, profile.EdgeBarrierDepthMeters);
            var fade = 1f - Mathf.Clamp01(edgeDistance / reach);
            if (fade <= 0.0001f)
                return 0f;

            fade = fade * fade * (3f - 2f * fade);
            var scale = Mathf.Max(200f, profile.IslandNoiseScaleMeters);
            var unit = (args.Noises.Barrier.Fbm(worldX / scale, worldZ / scale, 2) - 0.5f) * 2f;
            var modulation = 1f + MarginModulationSpread * Mathf.Clamp(unit, -1f, 1f);
            return profile.OceanMarginDepressionMeters * fade * modulation;
        }

        private static float ApplyOceanCoastHeights(            float raw,
            float worldX,
            float worldZ,
            float warpedOceanDist,
            in LandformComposeArgs args)
        {
            var profile = args.Profile;
            var seaLevel = args.SeaLevel;
            var height = WorldMapBoundaryUtility.EvaluateOceanCoastFalloff(
                raw,
                seaLevel,
                warpedOceanDist,
                profile.OceanCoastStripWidthMeters,
                profile.CoastFalloffWidthMeters,
                profile.EdgeBarrierDepthMeters,
                profile.OceanBeachMaxElevationMeters);

            var oceanBlend = WorldMapBoundaryUtility.EvaluateOceanCoastBlend(
                warpedOceanDist,
                profile.EdgeBarrierDepthMeters,
                profile.OceanCoastStripWidthMeters);
            if (oceanBlend < 1f)
                return ClampToAuthoredTrench(height, seaLevel, profile.OceanTrenchDepthMeters);

            var along = WorldMapBoundaryUtility.GetAlongEdgeCoordinate(
                worldX,
                worldZ,
                args.Bounds,
                PickOceanAlongSide(worldX, worldZ, args.Bounds, args.BoundaryLayout));
            var coastHeight = WorldMapBoundaryUtility.EvaluateOceanCoastHeight(new OceanCoastHeightParams
            {
                LandHeight = raw,
                SeaLevel = seaLevel,
                EdgeDistanceMeters = warpedOceanDist,
                StripDepthMeters = profile.EdgeBarrierDepthMeters,
                OffshoreWidthMeters = profile.OceanOffshoreWidthMeters,
                ShoreShelfWidthMeters = profile.OceanShoreShelfWidthMeters,
                BeachWidthMeters = profile.OceanBeachWidthMeters,
                BeachMaxElevationMeters = profile.OceanBeachMaxElevationMeters,
                TrenchDepthMeters = profile.OceanTrenchDepthMeters,
                TrenchSteepness = profile.OceanTrenchSteepness,
                TrenchNoiseAmplitudeMeters = profile.OceanTrenchNoiseAmplitudeMeters,
                AlongEdgeMeters = along,
                WorldX = worldX,
                WorldZ = worldZ,
                ShelfOuterDepthMeters = profile.OceanShelfOuterDepthMeters,
                ShelfInnerDepthMeters = profile.OceanShelfInnerDepthMeters,
                ShelfReefNoiseScaleMeters = profile.OceanShelfReefNoiseScaleMeters,
                ShelfReefNoiseAmplitudeMeters = profile.OceanShelfReefNoiseAmplitudeMeters,
                ShelfReefCoverage = profile.OceanShelfReefCoverage,
                Noise = args.Noises.Barrier
            });

            return ClampToAuthoredTrench(coastHeight, seaLevel, profile.OceanTrenchDepthMeters);
        }

        /// <summary>
        ///     Holds the sea at or above the authored trench floor. The margin depression lowers
        ///     <c>LandHeight</c>, and the trench blend anchors on it, so without this the margin depression
        ///     deepened the sea well past the authored trench: <c>oceanTrenchDepthMeters</c> is 80 while the
        ///     sea measured -104 to -123 m. Land is returned untouched.
        /// </summary>
        private static float ClampToAuthoredTrench(float height, float seaLevel, float trenchDepthMeters)
        {
            if (height >= seaLevel)
                return height;

            return Mathf.Max(height, seaLevel - Mathf.Max(0f, trenchDepthMeters));
        }

        private static float ApplyMountainEdgeBarrier(
            float height,
            float worldX,
            float worldZ,
            float edgeDistance,
            WorldMapEdgeSide nearestSide,
            in LandformComposeArgs args)
        {
            var profile = args.Profile;
            var noises = args.Noises;
            var octaves = args.Octaves;
            var stripBlend = WorldMapBoundaryUtility.EvaluateEdgeBarrierBlend(
                edgeDistance,
                profile.EdgeBarrierDepthMeters,
                profile.EdgeBarrierFalloffMeters);
            if (stripBlend <= GateEpsilon)
                return height;

            var along = WorldMapBoundaryUtility.GetAlongEdgeCoordinate(
                worldX,
                worldZ,
                args.Bounds,
                nearestSide);
            var noiseScale = Mathf.Max(1f, profile.EdgeBarrierNoiseScaleMeters);
            var ridged = noises.Barrier.Ridged(
                along / noiseScale,
                edgeDistance / (noiseScale * 0.32f),
                octaves.Barrier);
            var ridgedFine = noises.Barrier.Ridged(
                along / (noiseScale * 0.55f),
                edgeDistance / (noiseScale * 0.22f),
                octaves.BarrierFine);
            var macro = noises.Barrier.Fbm(
                along / (noiseScale * 2.4f),
                edgeDistance / noiseScale,
                octaves.BarrierMacro);
            var peak = args.SeaLevel + profile.EdgeBarrierPeakMeters *
                       (0.18f + ridged * 0.58f + ridgedFine * 0.24f);
            peak += (macro - 0.5f) * 2f * profile.EdgeBarrierNoiseAmplitudeMeters;
            peak += noises.Mountains.Ridged(
                        worldX * args.Scales.InvMBarrier,
                        worldZ * args.Scales.InvMBarrier,
                        4)
                    * profile.EdgeBarrierPeakMeters * 0.28f;
            height = Mathf.Lerp(height, peak, stripBlend);
            if (stripBlend > 0.5f)
                height = Mathf.Max(height, peak * stripBlend + height * (1f - stripBlend));
            return height;
        }

        private static float ApplyInlandDryFloorToCell(
            float height,
            float landMask,
            bool hasWarpedOcean,
            float warpedOceanDist,
            in LandformComposeArgs args)
        {
            var profile = args.Profile;
            var dryFloor = profile.InlandDryFloorMetersAboveSea;
            if (dryFloor <= 0f)
                return height;

            // Seafloor / channels stay wet; only dry the composed mainland/island pads.
            if (landMask < 0.5f)
                return height;

            if (!hasWarpedOcean)
                return Mathf.Max(height, args.SeaLevel + dryFloor);

            return WorldMapBoundaryUtility.ApplyInlandDryFloor(
                height,
                args.SeaLevel,
                warpedOceanDist,
                profile.OceanCoastStripWidthMeters,
                dryFloor,
                profile.InlandDryFloorBlendMeters);
        }

        private static WorldMapEdgeSide PickOceanAlongSide(
            float worldX,
            float worldZ,
            Rect bounds,
            WorldMapBoundaryLayout layout)
        {
            WorldMapBoundaryUtility.TryGetOceanEdgeDistance(
                worldX, worldZ, bounds, layout, out var best);
            if (layout.West == WorldMapBoundaryKind.Ocean &&
                Mathf.Approximately(worldX - bounds.xMin, best))
                return WorldMapEdgeSide.West;
            if (layout.East == WorldMapBoundaryKind.Ocean &&
                Mathf.Approximately(bounds.xMax - worldX, best))
                return WorldMapEdgeSide.East;
            if (layout.South == WorldMapBoundaryKind.Ocean &&
                Mathf.Approximately(worldZ - bounds.yMin, best))
                return WorldMapEdgeSide.South;
            return WorldMapEdgeSide.North;
        }
    }
}
