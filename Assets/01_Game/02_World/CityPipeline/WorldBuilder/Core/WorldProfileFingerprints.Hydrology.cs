namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Hydrology inputs that move the river course, terrain carve, and crossings.
    public static partial class WorldProfileFingerprints
    {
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
            hasher.Append(hydrology.OrganicCityRiverChance);
            hasher.Append(hydrology.AdditionalTownRivers);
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

    }
}
