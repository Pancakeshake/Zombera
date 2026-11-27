using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Per-texel natural surface accumulation for <see cref="WorldSurfacePainter"/>.</summary>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>How far from an inland water body the beach-sand guard reaches, in metres.</summary>
        private const float InlandBankWidthMeters = 14f;

        /// <summary>River-sand weight on the water itself - the bed and the river's spine.</summary>
        private const float InlandBedSandWeight = 0.9f;

        /// <summary>River-sand weight at the water's edge on a bank.</summary>
        private const float InlandBankSandWeight = 0.6f;

        private void PaintTexel(in PaintTexelArgs args)
        {
            var target = args.Target;
            SamplePlanningCell(args.WorldX, args.WorldZ, out var cx, out var cz);
            var cell = args.Landforms.Index(
                Mathf.Clamp(cx, 0, args.Landforms.Width - 1),
                Mathf.Clamp(cz, 0, args.Landforms.Height - 1));

            float elev;
            float slope;
            if (UseFastPaintSampling)
            {
                elev = LandformFieldSampling.SampleClamped(args.Landforms, cx, cz);
                slope = cell < args.Biomes.Slope.Length ? args.Biomes.Slope[cell] : 0f;
            }
            else
            {
                LandformFieldSampling.SampleElevAndSlopeBilinear(
                    args.Landforms, args.WorldX, args.WorldZ, out elev, out slope);
            }

            var biomeCoords = BiomeBilinearCoords.FromWorld(
                args.WorldX, args.WorldZ, _paintLandformOrigin, _paintInvLandformCellSize);

            var dominantIndex = cell < args.Biomes.DominantBiomeIndex.Length
                ? args.Biomes.DominantBiomeIndex[cell]
                : -1;
            string dominantId = null;
            var dominantWeight = 0f;
            if (dominantIndex >= 0 && dominantIndex < args.Biomes.BiomeStableIds.Length)
            {
                dominantId = args.Biomes.BiomeStableIds[dominantIndex];
                dominantWeight = biomeCoords.SampleWeight(args.Biomes, dominantIndex);
            }

            var snapshot = GetCellSnapshot(args.Landforms, args.Water, args.Biomes, cx, cz);
            // Which classification cell this texel sampled, recorded at the source. See the field-phase note in
            // WriteAttribution.cs: the tile seam lands exactly on a 16 m field cell edge, and whether the two
            // neighbouring cells actually disagree is the difference between a field bug and a painter bug.
            CaptureFieldPhase(cx, cz, args.Biomes, cell);
            CaptureBoundaryTexel(
                cx, cz,
                biomeCoords.X0, biomeCoords.Z0, biomeCoords.Tx, biomeCoords.Tz,
                dominantIndex, dominantId, dominantWeight,
                elev - args.SeaLevel, slope, snapshot.InteriorMask,
                args.WorldX, args.WorldZ);

            ClearNatural(target.Map, target.Z, target.X, target.Layers);
            AccumulateBiomeWeights(new AccumulatePaintArgs
            {
                Target = target,
                WorldX = args.WorldX,
                WorldZ = args.WorldZ,
                Landforms = args.Landforms,
                Biomes = args.Biomes,
                NaturalRecords = args.NaturalRecords,
                Cell = cell,
                Slope = slope,
                Elev = elev,
                SeaLevel = args.SeaLevel,
                Snapshot = snapshot,
                BiomeCoords = biomeCoords,
                ElevationLayers = ResolveBiomeElevationLayers(args.NaturalRecords, snapshot.DominantId),
                SandLayers = ResolveCoastalSandLayers(
                    args.Biomes, cell, args.NaturalRecords, snapshot.DominantId)
            });
            // Order matters: dropping same-family members lowers the texel's total, so the cap must run
            // BEFORE the normalize or the splatmap reaches MicroSplat under-weighted.
            LimitSameFamilyLayers(target.Map, target.Z, target.X, target.Layers);
            LimitLayersPerTexel(target.Map, target.Z, target.X, target.Layers);
            NormalizeNatural(target.Map, target.Z, target.X, target.Layers);
        }

        private void AccumulateBiomeWeights(in AccumulatePaintArgs args)
        {
            var decision = BuildBeachDecision(in args);
            // Each branch is tagged so the attribution report can name the OWNER of every layer. Without
            // this a layer's presence cannot be traced to a path, and the fix becomes a guess.
            EnterWritePath(PaintWritePath.CoastalSand);
            if (TryApplyOceanCoastal(in args, in decision))
                return;

            EnterWritePath(PaintWritePath.InlandWater);
            ApplyInlandWaterSurfaces(in args, in decision);
            EnterWritePath(PaintWritePath.BiomeStack);
            TryPaintInlandBase(in args, in decision);
            EnterWritePath(PaintWritePath.ElevationOverlay);
            ApplyElevationOverlays(in args, in decision);
            EnterWritePath(PaintWritePath.EdgeCoastal);
            TryApplyEdgeCoastalOverlay(in args, in decision);
            ApplyShelteredBeachSand(in args, in decision);
            EnterWritePath(PaintWritePath.Unknown);
        }

        /// <summary>What inland water means for a texel: the water itself, its bank, or neither.</summary>
        private enum InlandWaterRole
        {
            None,
            Water,
            Bank
        }

        /// <summary>
        ///     Runs the two inland-water fixes as SEPARATE, independently switchable steps.
        /// </summary>
        /// <remarks>
        ///     They were one method, and that made them untestable: a change to the beach-sand block and a
        ///     change to the river-sand placement moved the same numbers, so neither could be confirmed on its
        ///     own. Each now has its own switch and its own texel counter, logged with the layer tally, so one
        ///     can be measured with the other held still.
        /// </remarks>
        private void ApplyInlandWaterSurfaces(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            var role = ResolveInlandWaterRole(in decision, out var bankFade);
            if (role == InlandWaterRole.None)
                return;
            if (_blockBeachSandOnInlandWater)
                BlockBeachSandOnInlandWater(args.Target, role);
            if (_paintRiverSandOnInlandWater)
                PaintRiverSandOnInlandWater(args.Target, role, bankFade);
        }

        /// <summary>
        ///     Classifies a texel against INLAND water. "Inland" is "neither Ocean nor None" so this cannot
        ///     drift if the water-class enum gains members: anything that is water and is not the sea is inland.
        /// </summary>
        private InlandWaterRole ResolveInlandWaterRole(in BeachDecision decision, out float bankFade)
        {
            bankFade = 1f;
            if (decision.NearOceanCoast)
                return InlandWaterRole.None;
            if (decision.WaterClass != WorldWaterClass.Ocean &&
                decision.WaterClass != WorldWaterClass.None)
                return InlandWaterRole.Water;
            if (decision.WaterDist > _inlandWaterGuardMeters)
                return InlandWaterRole.None;
            bankFade = 1f - Mathf.Clamp01(decision.WaterDist / Mathf.Max(1f, _inlandWaterGuardMeters));
            return InlandWaterRole.Bank;
        }

        /// <summary>
        ///     FIX 1 - no beach sand around inland water, at any distance inside the guard.
        /// </summary>
        /// <remarks>
        ///     Zeroed rather than out-voted: which path laid the sand varied with the surrounding biome, so
        ///     scaling the family to nothing makes the outcome the same whichever path it came from. The guard
        ///     is deliberately wider than the classifier's shore band, because the rim that showed around
        ///     inland lakes was wider than the band that produced it.
        /// </remarks>
        private void BlockBeachSandOnInlandWater(in AlphamapWriteTarget target, InlandWaterRole role)
        {
            _ = role;
            ScaleToZero(target, _layerSand);
            ScaleToZero(target, _layerWetSand);
            ScaleToZero(target, _layerSand01);
            ScaleToZero(target, _layerBlackSand);
            _inlandBeachBlockedTexels++;
        }

        /// <summary>
        ///     FIX 2 - river sand on an inland water body's bed and spine, fading across its bank.
        /// </summary>
        private void PaintRiverSandOnInlandWater(
            in AlphamapWriteTarget target,
            InlandWaterRole role,
            float bankFade)
        {
            if (_layerRiverSand < 0)
                return;
            var amount = role == InlandWaterRole.Water
                ? InlandBedSandWeight
                : InlandBankSandWeight * bankFade;
            if (amount <= 0.02f)
                return;
            AddLayerByIndex(
                target.Map, target.Z, target.X, target.Layers, _layerRiverSand, amount);
            _inlandRiverSandTexels++;
        }

        private static void ScaleToZero(in AlphamapWriteTarget target, int layer)
        {
            if (layer >= 0 && layer < target.Layers)
                target.Map[target.Z, target.X, layer] = 0f;
        }

        private BeachDecision BuildBeachDecision(in AccumulatePaintArgs args)
        {
            var snapshot = args.Snapshot;
            var elevAbove = args.Elev - args.SeaLevel;
            var beachElevCap = EffectiveBeachMaxElevationMeters;
            var warpedDist = snapshot.EdgeDistMeters;
            var nearCoast = snapshot.NearOceanCoast;

            var waterClass = snapshot.WaterClass;
            if (waterClass == WorldWaterClass.Ocean &&
                !nearCoast &&
                elevAbove > beachElevCap)
            {
                waterClass = WorldWaterClass.None;
            }

            var beachStrength = ComputeBeachStrength(new BeachStrengthQueryArgs
            {
                ShoreWeight = snapshot.ShoreWeight,
                Elev = args.Elev,
                SeaLevel = args.SeaLevel,
                WaterDist = snapshot.WaterDist,
                WaterClass = waterClass,
                DominantId = snapshot.DominantId,
                NearOceanCoast = nearCoast,
                WarpedOceanEdgeDistMeters = warpedDist
            });
            var coastalT = CoastalSurfaceBlendUtility.CoastalBlendFactor(beachStrength);
            var beachElevOk = elevAbove <= beachElevCap;
            var onEdgeBeachBand = nearCoast;
            var forceBeachSand = onEdgeBeachBand && beachElevOk && args.Slope < 28f &&
                                 (coastalT > 0.04f ||
                                  snapshot.WaterDist < _oceanBeachMaxWaterDistanceMeters ||
                                  warpedDist <= EffectiveBeachOuterMeters * 0.9f);

            // Record the DECISION INPUTS, not just the outcome. Without this the only way to explain why one
            // tile painted sand and its neighbour painted grass was to guess which input differed - and the
            // first guess (WaterClass) was wrong.
            CaptureBeachDecision(
                coastalT, forceBeachSand, onEdgeBeachBand, nearCoast,
                args.ElevationLayers.GroundHasGrass, snapshot.DominantId,
                warpedDist, snapshot.WaterDist);
            // Same inputs, but recorded per ROW and per EDGE for the whole band. The banded capture above only
            // covers the first AttributionEdgeBand rows at the MIN-Z edge, and the boundary defect measured on
            // this world lies in three runs along the EAST edge - rows 74..84, 109..152 and 448..486 - none of
            // which that capture can see. Keyed on an edge bit so a tile's east-edge record cannot be compared
            // against its own west edge; without the bit the two overwrite and the comparison silently reads
            // samples 1000 m apart.
            CaptureDecisionRow(
                coastalT, forceBeachSand, onEdgeBeachBand, nearCoast,
                args.ElevationLayers.GroundHasGrass, snapshot.DominantId,
                warpedDist, snapshot.WaterDist, LandformColumn(args),
                args.WorldX, args.WorldZ, _currentPaintCellZ);

            return new BeachDecision
            {
                CoastalT = coastalT,
                BeachElevCap = beachElevCap,
                OnEdgeBeachBand = onEdgeBeachBand,
                ForceBeachSand = forceBeachSand,
                ElevAbove = elevAbove,
                WaterDist = snapshot.WaterDist,
                EdgeDist = warpedDist,
                Moisture = snapshot.Moisture,                WaterClass = waterClass,
                DominantId = snapshot.DominantId,
                NearOceanCoast = nearCoast,
                InteriorMask = snapshot.InteriorMask,
                InOceanBarrier = snapshot.InOceanBarrierStrip
            };
        }

        /// <summary>
        ///     The landform field's own X column for a texel. Recorded alongside every coastal blend call so a
        ///     seam can be attributed to two neighbouring tiles resolving DIFFERENT landform cells at the same
        ///     world X - which is what a hard, intermittent cut between tiles would look like numerically.
        /// </summary>
        private static int LandformColumn(in AccumulatePaintArgs args)
        {
            var landforms = args.Landforms;
            if (landforms == null || landforms.Width <= 0 || args.Cell < 0)
                return -1;
            return args.Cell % landforms.Width;
        }

        private bool TryApplyOceanCoastal(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            if (decision.WaterClass != WorldWaterClass.Ocean)
                return false;

            var sand = args.SandLayers;
            CaptureSeamCall(
                new AccCoastalCapture(
                    LandformColumn(args), 1f, decision.EdgeDist, decision.WaterDist, decision.ElevAbove,
                    args.WorldX, args.WorldZ, decision.WaterClass, true),
                true, decision.ForceBeachSand, decision.NearOceanCoast);
            ApplyCoastalBlend(new CoastalBlendApplyArgs
            {
                Target = args.Target,
                WorldX = args.WorldX,
                WorldZ = args.WorldZ,
                CoastalT = 1f,
                Slope = args.Slope,
                ElevAbove = decision.ElevAbove,
                WaterDist = decision.WaterDist,
                EdgeDist = decision.EdgeDist,
                Moisture = decision.Moisture,
                WaterClass = decision.WaterClass,
                DominantId = decision.DominantId,
                PreferWetSand = true,
                DrySandLayer = sand.DrySand,
                WetSandLayer = sand.WetSand,
                BlackSandLayer = sand.BlackSand,
                BlackSandCoast = sand.BlackSandCoast,
                Shelter = ShelterAt(args.Biomes, args.Cell)
            });
            return true;
        }

        /// <summary>
        ///     Signed shoreline shelter for a cell, or 0 (no opinion) when unavailable. Read straight from the
        ///     classified field so painter and classifier cannot drift apart.
        /// </summary>
        private static float ShelterAt(BiomeField biomes, int cell)
        {
            var shelter = biomes != null ? biomes.ShoreShelter : null;
            if (shelter == null || cell < 0 || cell >= shelter.Length)
                return 0f;

            return shelter[cell];
        }

        /// <summary>
        /// Inland base paint. The allocated <see cref="BiomeField"/> is the single authority here:
        /// the winning record's authored <see cref="WorldBiomeRecord.SurfaceWeights"/> always drive
        /// the base layers on every inland cell.
        /// </summary>
        private void TryPaintInlandBase(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            if (!decision.ForceBeachSand)
            {
                ApplyBlendedBiomeSurfaces(new BiomeBlendPaintArgs
                {
                    Target = args.Target,
                    Biomes = args.Biomes,
                    NaturalRecords = args.NaturalRecords,
                    Landforms = args.Landforms,
                    Cell = args.Cell,
                    Coords = args.BiomeCoords,
                    ElevAbove = decision.ElevAbove,
                    Slope = args.Slope,
                    InteriorMask = decision.InteriorMask,
                    WorldX = args.WorldX,
                    WorldZ = args.WorldZ,
                    NearOceanCoast = decision.NearOceanCoast
                });
            }

            FillSparseNaturalBase(in args, in decision);
        }

        private void FillSparseNaturalBase(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            var target = args.Target;
            if (SumNaturalLayers(target.Map, target.Z, target.X, target.Layers) >= 0.01f)
            {
                TryReinforceMainGrass(in args, in decision);
                return;
            }

            if (decision.ForceBeachSand)
                return;

            // Vegetation belongs to the biome: a record whose authored ground carries no grass
            // family never receives the shared main-grass mix, whatever its moisture says.
            //
            // ATTEMPTED AND REVERTED: replacing this boolean with a blended grass weight, so the mix faded with
            // how much of the texel's biome blend carried grass. Rationale was that a per-RECORD flag flipping
            // between neighbouring cells produces a hard cut. Measured result: every boundary metric came back
            // BYTE-IDENTICAL (94 rows over the 0.25 step bar, worst step 0.678 in L0, the same three row runs).
            // It could not have worked, for a structural reason worth knowing before trying anything similar:
            // the biome field is ~99% ONE-HOT, so there are no partial weights for a blend to be continuous
            // THROUGH - the two sides are 1 and 0 of different records, and weighting them by grass share gives
            // 1 and 0 again. Do not re-try this without first making the FIELD itself blended.
            if (!args.ElevationLayers.GroundHasGrass)
            {
                ApplyDominantSpecialtySurfaces(
                    target.Map, target.Z, target.X, target.Layers,
                    args.NaturalRecords, SpecialtyIdFor(in args, in decision), 1f);
                return;
            }

            if (ShouldUseMainGrassBase(
                    decision.WaterClass, decision.CoastalT, decision.DominantId,
                    decision.NearOceanCoast) ||
                (decision.DominantId == WorldBiomeIds.Shore && !decision.NearOceanCoast))
            {
                ApplyMainGrassMix(new MainGrassMixArgs
                {
                    Target = target,
                    WorldX = args.WorldX,
                    WorldZ = args.WorldZ,
                    Scale = 1f,
                    DominantId = decision.DominantId,
                    Moisture = decision.Moisture
                });
                return;
            }

            ApplyDominantSpecialtySurfaces(
                target.Map, target.Z, target.X, target.Layers,
                args.NaturalRecords, SpecialtyIdFor(in args, in decision), 1f);
        }

        /// <summary>
        ///     The biome whose authored stack paints this cell, with a beachless shore resolved to the biome
        ///     behind it. Shared by both specialty call sites so neither can quietly keep sanding the coast.
        /// </summary>
        private string SpecialtyIdFor(in AccumulatePaintArgs args, in BeachDecision decision) =>
            ResolveBeachlessShoreId(
                args.Biomes, args.Cell, decision.DominantId, args.WorldX, args.WorldZ,
                decision.NearOceanCoast);

        private void TryReinforceMainGrass(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            if (decision.ForceBeachSand)
                return;
            // See FillSparseNaturalBase: the blended-grass-weight variant of this gate was measured inert and
            // slower, and is reverted. The original per-record boolean is restored.
            if (!args.ElevationLayers.GroundHasGrass)
                return;
            if (!ShouldUseMainGrassBase(
                    decision.WaterClass, decision.CoastalT, decision.DominantId,
                    decision.NearOceanCoast))
                return;
            if (decision.CoastalT >= 0.35f)
                return;

            ApplyMainGrassMix(new MainGrassMixArgs
            {
                Target = args.Target,
                WorldX = args.WorldX,
                WorldZ = args.WorldZ,
                Scale = 0.35f,
                DominantId = decision.DominantId,
                Moisture = decision.Moisture
            });
        }

        private void ApplyElevationOverlays(
            in AccumulatePaintArgs args,
            in BeachDecision decision)
        {
            // The elevation ladder (dirt → highland grass → cliffs → rock/snow → peak exclusive)
            // always runs on top of the allocated biome base paint.
            var target = args.Target;
            var snowBiomeWeight = SampleSnowBiomeWeight(args.Biomes, args.BiomeCoords);
            if (decision.ForceBeachSand)
                return;

            if (!(decision.CoastalT > 0.6f && args.Slope < 12f))
            {
                ApplyValleyForestFloor(new ValleyForestFloorArgs
                {
                    Target = target,
                    ElevAbove = decision.ElevAbove,
                    Slope = args.Slope,
                    DominantId = decision.DominantId,
                    Moisture = decision.Moisture
                });
            }

            ApplyPeakSnow(
                target.Map, target.Z, target.X, target.Layers,
                args.WorldX, args.WorldZ, args.Slope, args.Elev, args.SeaLevel,
                decision.DominantId, snowBiomeWeight, decision.InteriorMask,
                decision.InOceanBarrier, decision.NearOceanCoast, args.ElevationLayers);
        }

        private void TryApplyEdgeCoastalOverlay(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            if (!decision.OnEdgeBeachBand)
                return;
            if (!(decision.CoastalT > 0.02f || decision.ForceBeachSand))
                return;

            var waterFade = Mathf.Clamp01(
                Mathf.Exp(-(decision.WaterDist - 1f) / Mathf.Max(4f, _beachInlandBlendMeters)));
            var edgeFade = Mathf.Clamp01(
                Mathf.Exp(-decision.EdgeDist / Mathf.Max(8f, _beachInlandBlendMeters * 1.25f)));
            var elevFade = 1f - Mathf.Clamp01(decision.ElevAbove / Mathf.Max(0.5f, decision.BeachElevCap));
            var coastFade = Mathf.Max(waterFade, edgeFade * Mathf.Max(elevFade, 0.4f));
            var overlayT = decision.ForceBeachSand
                ? Mathf.Max(decision.CoastalT, 0.55f) * Mathf.Max(coastFade, 0.55f)
                : Mathf.Max(decision.CoastalT, 0.35f * edgeFade) * coastFade;
            if (overlayT <= 0.02f && decision.ForceBeachSand)
                overlayT = 0.45f;
            if (overlayT <= 0.02f)
                return;

            var sand = args.SandLayers;
            CaptureSeamCall(
                new AccCoastalCapture(
                    LandformColumn(args), overlayT, decision.EdgeDist, decision.WaterDist, decision.ElevAbove,
                    args.WorldX, args.WorldZ, decision.WaterClass,
                    decision.WaterDist < 5f || decision.ElevAbove < 2.5f),
                false, decision.ForceBeachSand, decision.NearOceanCoast);
            ApplyCoastalBlend(new CoastalBlendApplyArgs
            {
                Target = args.Target,
                WorldX = args.WorldX,
                WorldZ = args.WorldZ,
                CoastalT = overlayT,
                Slope = args.Slope,
                ElevAbove = decision.ElevAbove,
                WaterDist = decision.WaterDist,
                EdgeDist = decision.EdgeDist,
                Moisture = decision.Moisture,
                WaterClass = decision.WaterClass,
                DominantId = decision.DominantId,
                PreferWetSand = decision.WaterDist < 5f || decision.ElevAbove < 2.5f,
                DrySandLayer = sand.DrySand,
                WetSandLayer = sand.WetSand,
                BlackSandLayer = sand.BlackSand,
                BlackSandCoast = sand.BlackSandCoast,
                Shelter = ShelterAt(args.Biomes, args.Cell)
            });
        }
    }
}

