// Pure ordered placement pipeline (PLAN §5.3): first failure wins, Vandalism is only a warning.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Runs the ten PLAN §5.3 checks in order and returns the FIRST failure. Every check after the first
    /// failure is skipped, so a pose with several problems reports exactly one reason.
    /// </summary>
    public static class PlacementValidator
    {
        /// <summary>Validate with the default tuning and no fortify anchor.</summary>
        public static PlacementResult Validate(
            BuildPieceDef def,
            int tier,
            PiecePose pose,
            IPlacementWorld world,
            IMaterialQuery materials)
        {
            return Validate(def, tier, pose, world, materials, PlacementTuning.Default, 0);
        }

        /// <summary>Validate with the default tuning and an explicit fortify anchor to skip.</summary>
        public static PlacementResult Validate(
            BuildPieceDef def,
            int tier,
            PiecePose pose,
            IPlacementWorld world,
            IMaterialQuery materials,
            int excludeAnchorId)
        {
            return Validate(def, tier, pose, world, materials, PlacementTuning.Default, excludeAnchorId);
        }

        /// <summary>Validate with custom slope limits and no fortify anchor.</summary>
        public static PlacementResult Validate(
            BuildPieceDef def,
            int tier,
            PiecePose pose,
            IPlacementWorld world,
            IMaterialQuery materials,
            PlacementTuning tuning)
        {
            return Validate(def, tier, pose, world, materials, tuning, 0);
        }

        /// <summary>The full ordered pipeline. Materials are checked at <paramref name="tier"/>'s cost.</summary>
        public static PlacementResult Validate(
            BuildPieceDef def,
            int tier,
            PiecePose pose,
            IPlacementWorld world,
            IMaterialQuery materials,
            PlacementTuning tuning,
            int excludeAnchorId)
        {
            RequireArguments(def, world, materials);
            if (!def.TryGetTier(tier, out var tierInfo))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(tier),
                    tier,
                    "Piece '" + def.Id + "' supports tiers " + def.MinTier + ".." + def.MaxTier + ".");
            }

            // 1-3: state, tile, slope.
            if (!world.GameStatePlaying)
            {
                return PlacementResult.Failure(PlacementReason.NotPlaying);
            }

            if (!world.TileReady(pose.Position))
            {
                return PlacementResult.Failure(PlacementReason.TileNotReady);
            }

            var maxSlope = tuning.MaxSlopeDegreesFor(def);
            if (world.SlopeDegreesAt(pose.Position.X, pose.Position.Z) > maxSlope)
            {
                return PlacementResult.Failure(PlacementReason.Slope);
            }

            // 4-7: footprint checks, in table order.
            var footprint = Footprint2D.FromDef(def, pose);
            if (world.OverlapsBlocking(footprint, excludeAnchorId))
            {
                return PlacementResult.Failure(PlacementReason.Overlap);
            }

            if (PadRules.Decide(world.FootprintHeightError(footprint)) == PadDecision.NeedsPad)
            {
                return PlacementResult.Failure(PlacementReason.NeedsPad);
            }

            if (!world.ReachableByBuilder(pose.Position))
            {
                return PlacementResult.Failure(PlacementReason.Unreachable);
            }

            if (world.BlocksOnlyOccupiedEntrance(footprint))
            {
                return PlacementResult.Failure(PlacementReason.BlocksEntrance);
            }

            // 8: Vandalism is a warning, so it never short-circuits the remaining checks.
            var warning = world.OwnedByOther(pose.Position, out _)
                ? PlacementWarning.Vandalism
                : PlacementWarning.None;

            // 9-10: materials, then tile bounds.
            if (!materials.Has(tierInfo.Cost))
            {
                return PlacementResult.Failure(PlacementReason.NoMaterials, warning);
            }

            if (!world.InsideResolvedTile(pose.Position))
            {
                return PlacementResult.Failure(PlacementReason.OutOfTile, warning);
            }

            return PlacementResult.Success(warning);
        }

        /// <summary>Validate a pre-built request.</summary>
        public static PlacementResult Validate(PlacementRequest request, IPlacementWorld world, IMaterialQuery materials)
        {
            return Validate(
                request.Def,
                request.Tier,
                request.Pose,
                world,
                materials,
                PlacementTuning.Default,
                request.ExcludeAnchorId);
        }

        private static void RequireArguments(BuildPieceDef def, IPlacementWorld world, IMaterialQuery materials)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            if (materials == null)
            {
                throw new ArgumentNullException(nameof(materials));
            }
        }
    }
}
