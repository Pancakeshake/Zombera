using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Stable fingerprints for generation profiles used by WorldPlan and cache keys.</summary>
    public static partial class WorldProfileFingerprints
    {
        public static ulong Compute(WorldGenerationProfile profile)
        {
            var hasher = new StableHash64(0x50524F46494C4501UL);
            if (profile == null)
                return hasher.Finalize();

            hasher.Append(profile.ProfileVersion);
            AppendMapSize(ref hasher, profile.MapSizeSettings);
            AppendTerrainGrid(ref hasher, profile.TerrainGrid);
            AppendLandforms(ref hasher, profile.Landforms);
            AppendHydrology(ref hasher, profile.Hydrology);
            AppendRoads(ref hasher, profile.RoadNetworkSettings);
            AppendWater(ref hasher, profile.Water);
            AppendEnvironment(ref hasher, profile.Environment);
            AppendNature(ref hasher, profile.Nature);
            AppendBiomes(ref hasher, profile.Biomes);
            AppendTerrainPaint(ref hasher, profile.TerrainPaint);
            AppendSurfacePalette(ref hasher, profile.Surfaces);
            return hasher.Finalize();
        }

        /// <summary>
        /// Biome identity, surface weights, and the authored land-share budget that drives the
        /// region allocator. Any of these changing must invalidate cached worlds.
        /// </summary>
        public static void AppendBiomes(ref StableHash64 hasher, WorldBiomePalette palette)
        {
            // Coast band is a paint band owned here, so it belongs in biome identity.
            hasher.Append(palette != null ? palette.OceanCoastBandWidthMeters : 0f);

            var records = palette?.Biomes;
            if (records == null) return;

            hasher.Append(records.Count);
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record == null) continue;

                hasher.Append(record.StableId);
                hasher.Append(record.Priority);
                hasher.Append(record.BuildabilityMultiplier);
                hasher.Append(record.RoadCostMultiplier);
                hasher.Append(record.MinLandSharePercent);
                hasher.Append(record.MaxLandSharePercent);
                hasher.Append(record.CliffSemantic);
                hasher.Append(record.HighRockSemantic);
                hasher.Append(record.PeakSemantic);
                hasher.Append(record.PeakCapStrength);
                hasher.Append(record.MidRockSemantic);
                hasher.Append(record.CliffBandOffsetMeters);
                hasher.Append(record.ShoreSandSemantic);
                hasher.Append(record.ShoreWetSandSemantic);
                hasher.Append(record.IsCityAreaOverlay ? 1 : 0);
                AppendCurve(ref hasher, record.TemperatureCurve);
                AppendCurve(ref hasher, record.MoistureCurve);
                AppendCurve(ref hasher, record.ElevationCurve);
                AppendCurve(ref hasher, record.SlopeCurve);

                var surfaces = record.SurfaceWeights;
                if (surfaces == null) continue;
                hasher.Append(surfaces.Count);
                for (var s = 0; s < surfaces.Count; s++)
                {
                    var surface = surfaces[s];
                    if (surface == null) continue;
                    hasher.Append(surface.SurfaceSemantic);
                    hasher.Append(surface.Weight);
                }
            }
        }

        public static void AppendMapSize(ref StableHash64 hasher, WorldMapSizeSettings settings)
        {
            if (settings == null) return;
            hasher.Append(settings.SmallTilesPerSide);
            hasher.Append(settings.MediumTilesPerSide);
            hasher.Append(settings.LargeTilesPerSide);
            hasher.Append(settings.SmallOceanRingTiles);
            hasher.Append(settings.MediumOceanRingTiles);
            hasher.Append(settings.LargeOceanRingTiles);
            hasher.Append(settings.SmallMetropolisCount);
            hasher.Append(settings.SmallCityCount);
            hasher.Append(settings.SmallSettlementMinCount);
            hasher.Append(settings.SmallSettlementMaxCount);
            hasher.Append(settings.MediumMetropolisCount);
            hasher.Append(settings.MediumCityCount);
            hasher.Append(settings.MediumSettlementMinCount);
            hasher.Append(settings.MediumSettlementMaxCount);
            hasher.Append(settings.LargeMetropolisCount);
            hasher.Append(settings.LargeCityCount);
            hasher.Append(settings.LargeSettlementMinCount);
            hasher.Append(settings.LargeSettlementMaxCount);
            // Small/Medium city targets are gone from the hash: every tier resolves the large hierarchy now, so
            // hashing them alongside LargeCityTarget only hashed the same number three times.
            hasher.Append(settings.LargeCityTarget);
            hasher.Append(settings.InitialPlayAreaRadiusTiles);
            hasher.Append(settings.EdgeClearanceMeters);
        }

        public static void AppendTerrainGrid(ref StableHash64 hasher, TerrainGridProfile grid)
        {
            if (grid == null) return;
            hasher.Append(grid.HeightmapResolution);
            hasher.Append(grid.AlphamapResolution);
            hasher.Append(grid.BaseMapResolution);
            hasher.Append(grid.TerrainVerticalSize);
            hasher.Append(grid.SeaLevelOffsetY);
            hasher.Append(grid.DetailResolution);
            hasher.Append(grid.DetailSamplesPerPatch);
        }

        public static void AppendLandforms(ref StableHash64 hasher, LandformProfile landforms)
        {
            if (landforms == null) return;
            hasher.Append(landforms.LandformAlgorithmVersion);
            hasher.Append(landforms.ContinentalnessSeedOffset);
            hasher.Append(landforms.DomainWarpSeedOffset);
            hasher.Append(landforms.HillsSeedOffset);
            hasher.Append(landforms.MountainSeedOffset);
            hasher.Append(landforms.ContinentalnessScale);
            hasher.Append(landforms.DomainWarpScale);
            hasher.Append(landforms.HillsScale);
            hasher.Append(landforms.MountainScale);
            hasher.Append(landforms.ContinentalnessAmplitude);
            hasher.Append(landforms.DomainWarpAmplitude);
            hasher.Append(landforms.HillsAmplitude);
            hasher.Append(landforms.MountainAmplitude);
            hasher.Append(landforms.ResidualMountainAmplitudeMeters);
            hasher.Append(landforms.PlainsBias);
            hasher.Append(landforms.MainlandMaskLo);
            hasher.Append(landforms.MainlandMaskHi);
            hasher.Append(landforms.CoastFalloffWidthMeters);
            hasher.Append(landforms.OceanCoastErosionAmplitudeMeters);
            hasher.Append(landforms.OceanCoastErosionScaleMeters);
            hasher.Append(landforms.OceanCoastDisplacementRingFraction);
            hasher.Append(landforms.OceanCoastInlandBiasRingFraction);
            hasher.Append(landforms.OceanCoastPerEdgeAmplitudeMin);
            hasher.Append(landforms.OceanCoastPerEdgeAmplitudeMax);
            hasher.Append(landforms.OceanCoastMinWetMarginRingFraction);
            hasher.Append(landforms.OceanCoastDomainWarpRingFraction);
            hasher.Append(landforms.InlandDryFloorMetersAboveSea);
            hasher.Append(landforms.InlandDryFloorBlendMeters);
            hasher.Append(landforms.IslandNoiseScaleMeters);
            hasher.Append(landforms.ArchipelagoNoiseScaleMeters);
            hasher.Append(landforms.IslandPeakThreshold);
            hasher.Append(landforms.ArchipelagoPeakThreshold);
            hasher.Append(landforms.ThermalErosionIterations);
            hasher.Append(landforms.ThermalTalusAngleDegrees);
            hasher.Append(landforms.ThermalTransferFraction);
            hasher.Append(landforms.ForceOceanOnAllEdges ? 1 : 0);
            hasher.Append(landforms.OceanEdgeChance);
            hasher.Append(landforms.AllowLandlockedMaps ? 1 : 0);
            hasher.Append(landforms.UseBiomeRegionAllocation ? 1 : 0);
            hasher.Append(landforms.BiomeRegionMinPatchKm2);
            hasher.Append(landforms.BiomeRegionCompactnessBias);
            hasher.Append(landforms.BiomeRegionSinglePatchPerBiome ? 1 : 0);
            hasher.Append(landforms.BiomeForcedBoostScale);
            hasher.Append(landforms.EdgeBarrierDepthMeters);
            hasher.Append(landforms.EdgeBarrierPeakMeters);
            hasher.Append(landforms.EdgeBarrierFalloffMeters);
            hasher.Append(landforms.EdgeBarrierNoiseScaleMeters);
            hasher.Append(landforms.EdgeBarrierNoiseAmplitudeMeters);
            hasher.Append(landforms.EdgeBarrierSeedOffset);
            hasher.Append(landforms.OceanOffshoreWidthMeters);
            hasher.Append(landforms.OceanShoreShelfWidthMeters);
            hasher.Append(landforms.OceanBeachWidthMeters);
            hasher.Append(landforms.OceanBeachMaxElevationMeters);
            hasher.Append(landforms.OceanTrenchDepthMeters);
            hasher.Append(landforms.OceanTrenchSteepness);
            hasher.Append(landforms.OceanTrenchNoiseAmplitudeMeters);
            hasher.Append(landforms.OceanShelfOuterDepthMeters);
            hasher.Append(landforms.OceanShelfInnerDepthMeters);
            hasher.Append(landforms.OceanShelfReefNoiseScaleMeters);
            hasher.Append(landforms.OceanShelfReefNoiseAmplitudeMeters);
            hasher.Append(landforms.OceanShelfReefCoverage);
            hasher.Append(landforms.InteriorMountainsEnabled ? 1 : 0);
            hasher.Append(landforms.InteriorMountainRangeCount);
            hasher.Append(landforms.InteriorMountainPeakMeters);
            hasher.Append(landforms.InteriorMountainWidthMeters);
            hasher.Append(landforms.InteriorMountainLengthMeters);
            hasher.Append(landforms.InteriorMountainRuggedness);
            hasher.Append(landforms.InteriorMountainSeedOffset);
            hasher.Append(landforms.InteriorRollingScaleMeters);
            hasher.Append(landforms.InteriorRollingAmplitudeMeters);
            hasher.Append(landforms.InteriorReliefInsetMeters);
            hasher.Append(landforms.InteriorHillsMultiplier);
            hasher.Append(landforms.FoothillSkirtMeters);
            hasher.Append(landforms.CrestSharpness);
            hasher.Append(landforms.SaddleDepth);
            hasher.Append(landforms.OrogenWarpFraction);
            hasher.Append(landforms.StructuralValleyDepthMeters);
            hasher.Append(landforms.MicroDetailAmplitudeMeters);
            hasher.Append(landforms.MaxOrogenCoverageFraction);
            hasher.Append(landforms.MinLowlandSlope12Fraction);
            hasher.Append(landforms.MinPassCountPerRange);
            hasher.Append(landforms.HighwayPassMaxSlopeDegrees);
            hasher.Append(landforms.PassCorridorHalfWidthMeters);
            hasher.Append(landforms.CityPadAlgorithmVersion);
            hasher.Append(landforms.CityPadFlatMarginMeters);
            hasher.Append(landforms.CityPadPlateauSlopeMeters);
            hasher.Append(landforms.CityPadFalloffMinMeters);
            hasher.Append(landforms.CityPadFalloffMaxMeters);
            hasher.Append(landforms.CityPadCornerRadiusFraction);
            hasher.Append(landforms.CityPadHydrologyPruneMarginMeters);
            hasher.Append(landforms.CityPadApproachSlopeDegrees);
            hasher.Append(landforms.CityPadMaxContinuityDegrees);
            hasher.Append(landforms.CityPadEdgeRelaxEnabled ? 1 : 0);
            hasher.Append(landforms.CityPadEdgeRelaxMaxIterations);
            hasher.Append(landforms.CityPadMinClearanceAboveSeaMeters);
            hasher.Append(landforms.CityPadMaxReclaimDepthMeters);
            AppendCurve(ref hasher, landforms.MountainMaskCurve);
        }

        public static void AppendRoads(ref StableHash64 hasher, RoadNetworkSettings roads)
        {
            if (roads == null) return;
            hasher.Append(roads.maxHighwayRoadSlopeDegrees);
            hasher.Append(roads.highwayTerrainShoulderMeters);
            hasher.Append(roads.highwayTerrainBlendMeters);
            hasher.Append(roads.highwayCoarseCorridorBlendMeters);
            hasher.Append(roads.highwayTerrainBedClearanceMeters);
            hasher.Append(roads.fastHighwayTerrainFollowSmoothingIterations);
            hasher.Append(roads.fastHighwayMaxCutFillMeters);
            hasher.Append(roads.fastHighwayMaxCutFillCeilingMeters);
            hasher.Append(roads.fastHighwaySteepGradeStartDegrees);
            hasher.Append(roads.fastHighwaySteepGradeFullDegrees);
            hasher.Append(roads.fastHighwaySteepFeatherExtraMeters);
            hasher.Append(roads.fastHighwayRoadBedShoulderMeters);
            hasher.Append(roads.fastHighwayRoadBedFeatherMeters);
            hasher.Append(roads.applyFinalHighwayRoadBedAlignment ? 1 : 0);
            hasher.Append(roads.terrainShoulderMeters);
            hasher.Append(roads.planInterCityHighwaysBeforePads ? 1 : 0);
            hasher.Append(roads.connectCitiesWithHighways ? 1 : 0);
            hasher.Append(roads.highwayExtraLoopChance);
            hasher.Append(roads.highwaySnowTunnelExtraLinks);
            hasher.Append(roads.highwaySnowTunnelMinPeakHeightMeters);
            hasher.Append(roads.highwayMinLinkDistanceMeters);
            hasher.Append(roads.maxConnectivityRerollAttemptsPerCity);
            hasher.Append(roads.enableTerrainValidatedInfrastructureFallback ? 1 : 0);
            hasher.Append(roads.infrastructureSpanTransitionMeters);
            hasher.Append(roads.infrastructureFallbackMaxSurfaceSlopeDegrees);
            hasher.Append(roads.enableMountainTunnels ? 1 : 0);
            hasher.Append(roads.tunnelEnterable ? 1 : 0);
            hasher.Append(roads.tunnelMinCoverMeters);
            hasher.Append(roads.tunnelMinPeakElevationAboveSeaMeters);
            hasher.Append(roads.tunnelRequireMajorOrogenCore ? 1 : 0);
            hasher.Append(roads.tunnelMinOrogenCoreMask);
            hasher.Append(roads.tunnelMinLengthMeters);
            hasher.Append(roads.tunnelMaxLengthMeters);
            hasher.Append(roads.tunnelPortalDaylightMeters);
            hasher.Append(roads.tunnelHoleApproachMeters);
            hasher.Append(roads.tunnelHoleShoulderMeters);
            hasher.Append(roads.tunnelPadExclusionMeters);
            hasher.Append(roads.tunnelChordMinPathToChordRatio);
            hasher.Append(roads.tunnelChordSampleStepMeters);
            hasher.Append(roads.tunnelChordAlgorithmVersion);
            hasher.Append(roads.roadSurfaceLiftMeters);
            hasher.Append(roads.rerouteRoadsWithTerrainPathfinding ? 1 : 0);
            hasher.Append(roads.pathfindingCellSizeMeters);
            hasher.Append(roads.highwayPathfindingCellSizeMeters);
            hasher.Append(roads.pathfindingMaxExpandedNodes);
            hasher.Append(roads.simplifySharpTurnsAfterPathfinding ? 1 : 0);
            hasher.Append(roads.cityExitUseDirectSpokes ? 1 : 0);
            hasher.Append(roads.fallbackToStraightPathWhenPathfindingFails ? 1 : 0);
            hasher.Append(roads.removePathfindingLoops ? 1 : 0);
            hasher.Append(roads.filterSteepRoadPointsAfterRefinement ? 1 : 0);
            hasher.Append(roads.pathfindingMarginMeters);
            // Hub Roads stage may skip pad/highway heightmap writes after ApplyCityPads.
            // v7: fail-loud highways + soft-cost A*.
            hasher.Append(7); // roadTerrainWritePolicyVersion
        }

        private static void AppendCurve(ref StableHash64 hasher, AnimationCurve curve)
        {
            if (curve == null)
            {
                hasher.Append(0);
                return;
            }

            var keys = curve.keys;
            hasher.Append(keys.Length);
            for (var i = 0; i < keys.Length; i++)
            {
                hasher.Append(keys[i].time);
                hasher.Append(keys[i].value);
                hasher.Append(keys[i].inTangent);
                hasher.Append(keys[i].outTangent);
            }
        }

        public static void AppendHydrology(ref StableHash64 hasher, HydrologyProfile hydrology)
        {
            if (hydrology == null) return;
            hasher.Append(hydrology.HydrologyAlgorithmVersion);
            hasher.Append(hydrology.WaterCrossingAlgorithmVersion);
            hasher.Append(hydrology.SeaLevelWorldY);
            hasher.Append(hydrology.CellSizeMeters);
            // The authored water controls. Everything that used to be hashed here - stems, tributaries,
            // meander, accumulation curves, the eleven lake gates - was deleted with the tracer, because
            // nothing reads it any more. A fingerprint may only hash what can still change the world: hashing
            // a dead knob made a meaningless edit invalidate a good world.
            hasher.Append(hydrology.RiverWidthMeters);
            // The carve opening and the concealed overlap it derives. Both decide how wide a hole is dug under a
            // ribbon of unchanged width, so a change here rebuilds terrain without changing the water mesh - which
            // is exactly the kind of edit that used to be silently skipped.
            hasher.Append(hydrology.CarveOpeningWidthMeters);
            hasher.Append(hydrology.ConcealedEdgeOverlapMeters);
            hasher.Append(hydrology.LakeWidthMeters);
            hasher.Append(hydrology.EdgeBurialMeters);
            hasher.Append(hydrology.DitchDepthMeters);
            hasher.Append(hydrology.FollowTerrain ? 1 : 0);
            hasher.Append(hydrology.MaxWaterSurfaceElevationAboveSeaMeters);
            hasher.Append(hydrology.CityWaterSetbackMeters);
            hasher.Append(hydrology.CityPadWaterClearanceMeters);
            hasher.Append(hydrology.ShoreBlendWidthMeters);
            hasher.Append(hydrology.CarveShoulderWidthMeters);
            hasher.Append(hydrology.InlandWaterBankFreeboardMeters);
            hasher.Append(hydrology.RiverCarveStrength);
            AppendRiverCarveTuning(ref hasher, hydrology.RiverCarveTuning);
            hasher.Append(hydrology.MinLakeBedDepthBelowSea);
            hasher.Append(hydrology.MinRiverBedDepthBelowSea);
            hasher.Append(hydrology.FordMaxDepthMeters);
            hasher.Append(hydrology.FordMaxWidthMeters);
            hasher.Append(hydrology.FordMaxBankSlopeDegrees);
            hasher.Append(hydrology.CausewayMaxDepthMeters);
            hasher.Append(hydrology.CausewayMaxWidthMeters);
            hasher.Append(hydrology.BridgeCorridorMaxDepthMeters);
            hasher.Append(hydrology.WaterSoftCostPerMeterDepth);
            hasher.Append(hydrology.BridgeDeckClearanceMeters);
            hasher.Append(hydrology.InlandBridgeDeckClearanceMeters);
            hasher.Append(WorldWaterPlacementGate.DefaultMinDistanceToWaterMeters);
            AppendRiverRouting(ref hasher, hydrology);
        }

        /// <summary>
        ///     Hashes the route-search cost model and the downstream grade limit.
        /// </summary>
        /// <remarks>
        ///     ROUTING DECIDES WHERE THE WATER GOES, so a change to any of these moves the course, the carve and the
        ///     rendered spline. They used to be <c>const</c> fields inside the pad router, which made them immune to
        ///     a fingerprint only because they could not be edited without a recompile. Now that they are authored
        ///     they must be hashed, or retuning the search would appear to do nothing until the editor restarted.
        /// </remarks>
        public static void AppendRiverRouting(ref StableHash64 hasher, HydrologyProfile hydrology)
        {
            hasher.Append(hydrology.RouteApronPenaltyPerMeter);
            hasher.Append(hydrology.RouteLateralPenaltyPerMeter);
            hasher.Append(hydrology.RouteUphillPenaltyPerMeter);
            hasher.Append(hydrology.RouteMaxLocalReliefMeters);
            hasher.Append(hydrology.RouteReliefPenaltyPerMeter);
            hasher.Append(hydrology.RouteMaxStepDropMeters);
            hasher.Append(hydrology.RouteTurnPenaltyPer45Degrees);
            hasher.Append(hydrology.RouteDetourWindowMeters);
            hasher.Append(hydrology.RouteSearchBudget);
            hasher.Append(hydrology.MaxDownstreamGrade);
            hasher.Append(hydrology.RouteObstacleClearanceMeters);
            // Decides where the course TERMINATES, so it moves the mouth, the last few hundred metres of course
            // and the channel dug through the shelf - terrain, not just routing.
            hasher.Append(hydrology.RouteMinMouthDepthMeters);
        }

        /// <summary>
        ///     Hashes every authored carve-shape value on the optional <see cref="RiverCarveTuningProfile"/>.
        ///     <para>
        ///     WHY THIS EXISTS. This asset overrides the corresponding <see cref="HydrologyProfile"/> fields for
        ///     the carve, but it was hashed NOWHERE, so editing it changed no fingerprint. The build session then
        ///     matched and <c>WorldBuilderService.EnsureBuildSession</c> early-returned without rebuilding - so
        ///     every carve-tuning edit was a SILENT NO-OP in-session, and a save written under the old tuning
        ///     still validated against the new one. A tuning surface that appears to work and does nothing is
        ///     worse than one that is absent.
        ///     </para>
        ///     <para>
        ///     Every getter is appended, including the ones currently inert in production, because "inert" is a
        ///     property of today's other values and has changed twice in this project already. A test asserts the
        ///     field count so a new knob cannot be added without appearing here.
        ///     </para>
        /// </summary>
        public static void AppendRiverCarveTuning(ref StableHash64 hasher, RiverCarveTuningProfile tuning)
        {
            if (tuning == null)
            {
                hasher.Append(string.Empty);
                return;
            }

            hasher.Append(tuning.BedWidthFraction);
            hasher.Append(tuning.BedFloorCells);
            hasher.Append(tuning.BedClearanceMeters);
            hasher.Append(tuning.EdgeBurialFraction);
            hasher.Append(tuning.BankShoulderMeters);
            // The slope-aware ceiling and limit decide how wide the shoulder resolves to, so they move terrain
            // even when the floor above is untouched - exactly the edit that would otherwise appear to do
            // nothing until the session restarted.
            hasher.Append(tuning.MaxBankShoulderMeters);
            hasher.Append(tuning.MaxBankSlopeDegrees);
            hasher.Append(tuning.BankFreeboardMeters);
            hasher.Append(tuning.BankSealReachMeters);
            hasher.Append(tuning.BedSealMarginCells);
            hasher.Append(tuning.CarveStrength);
            hasher.Append(tuning.LakeBedWidthFraction);
        }

        /// <summary>
        ///     Appends every water setting that can change generated geometry, presentation or query answers.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     EXHAUSTIVE BY CONTRACT, and <c>WaterProfileFingerprintTests</c> enforces it by reflecting over every
        ///     <c>[SerializeField]</c> on <see cref="WorldWaterProfile"/> and asserting each one moves this hash. That
        ///     test is the reason a new field cannot quietly ship without a fingerprint term: the alternative is a
        ///     setting that appears to do nothing until the session is restarted, which already cost this pipeline
        ///     real debugging time.
        ///     </para>
        ///     <para>
        ///     The order follows the profile's own section order - Global, Ocean, Lake, River, Carve, Rendering, Foam,
        ///     Volume, Underwater, Quality - so a reader comparing the two files can see a missing term immediately.
        ///     Colours are appended channel by channel because <c>StableHash64</c> has no Color overload.
        ///     </para>
        /// </remarks>
        public static void AppendWater(ref StableHash64 hasher, WorldWaterProfile water)
        {
            if (water == null) return;

            // Global
            hasher.Append(water.SeaLevelWorldY);

            // Ocean
            hasher.Append(water.OceanWindSpeedKph);
            hasher.Append(water.OceanWaveWeight);
            hasher.Append(water.WindDirectionDegrees);
            hasher.Append(water.OceanChunkCount);

            // Lake
            hasher.Append(water.LakeWindSpeedKph);
            hasher.Append(water.LakeWaveWeight);
            hasher.Append(water.LakeRenderHalfWidthMeters);

            // River
            hasher.Append(water.RiverRenderHalfWidthMeters);
            hasher.Append(water.RiverMinimumFlowSpeedMetersPerSecond);
            hasher.Append(water.RiverMaximumFlowSpeedMetersPerSecond);

            // Carve
            hasher.Append(water.BankHeightTolerance);
            hasher.Append(water.MaximumEdgeError);
            hasher.Append(water.MinimumBedClearance);
            hasher.Append(water.RepairPassLimit);
            hasher.Append(water.MinPointSpacing);
            hasher.Append(water.MaxPointSpacing);

            // Rendering
            AppendColor(ref hasher, water.ShallowColor);
            AppendColor(ref hasher, water.DeepColor);
            hasher.Append(water.DepthTintFadeMeters);
            AppendColor(ref hasher, water.Absorption);
            hasher.Append(water.RefractionStrengthMeters);
            hasher.Append(water.ReflectionStrength);
            hasher.Append(water.ReflectionRoughness);

            // Foam
            hasher.Append(water.EnableFoam ? 1 : 0);
            hasher.Append(water.FoamStrength);
            hasher.Append(water.FoamShoreWidthMeters);

            // Volume
            hasher.Append(water.VolumeGridCellSizeMeters);

            // Underwater
            AppendColor(ref hasher, water.UnderwaterFogColor);
            hasher.Append(water.UnderwaterFogDensity);
            hasher.Append(water.UnderwaterTransitionMeters);

            // Quality
            hasher.Append((int)water.Quality);
        }

        private static void AppendColor(ref StableHash64 hasher, UnityEngine.Color color)
        {
            hasher.Append(color.r);
            hasher.Append(color.g);
            hasher.Append(color.b);
            hasher.Append(color.a);
        }

        public static void AppendEnvironment(ref StableHash64 hasher, WorldEnvironmentProfile environment)
        {
            if (environment == null) return;
            hasher.Append(environment.StartingWeatherId);
            hasher.Append(environment.TransitionDurationSeconds);
            hasher.Append(environment.ChangeIntervalMinHours);
            hasher.Append(environment.ChangeIntervalMaxHours);
            hasher.Append(environment.BindGameplayCamera ? 1 : 0);
            hasher.Append(environment.EnableFog ? 1 : 0);
            hasher.Append(environment.EnableVolumetricFog ? 1 : 0);
            hasher.Append(environment.FogDensity);
            hasher.Append(environment.FogHeightFalloff);
            hasher.Append(environment.FogHeightWorldY);
            hasher.Append(environment.EnableVolumetricClouds ? 1 : 0);
            hasher.Append(environment.VolumetricCloudCoverage);
            hasher.Append(environment.VolumetricCloudDensity);
            hasher.Append(environment.EnableFlatClouds ? 1 : 0);
            hasher.Append(environment.EnableCirrusClouds ? 1 : 0);
            hasher.Append(environment.CirrusCloudAlpha);
            hasher.Append(environment.CirrusCloudCoverage);
            var weights = environment.WeatherWeights;
            if (weights == null) return;
            for (var i = 0; i < weights.Length; i++)
            {
                var entry = weights[i];
                if (entry == null) continue;
                hasher.Append(entry.WeatherId);
                hasher.Append(entry.Weight);
                hasher.Append(entry.BiomeOrRegionFilter);
            }
        }

        public static void AppendNature(ref StableHash64 hasher, WorldNatureProfile nature)
        {
            if (nature == null) return;
            var entries = nature.Entries;
            if (entries == null) return;
            hasher.Append(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                hasher.Append(entry.StableId);
                hasher.Append((int)entry.PlacementMode);
                hasher.Append(entry.ElevationRangeMeters.x);
                hasher.Append(entry.ElevationRangeMeters.y);
                hasher.Append(entry.RequireGrassSurface ? 1 : 0);
                hasher.Append(entry.MinGrassWeight);
                hasher.Append(entry.DensityPerKm2);
                hasher.Append(entry.MaxInstancesPerTile);
            }
        }
    }
}
