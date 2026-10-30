// Tuning for the 3 m placement lattice and its yaw quantisation (PLAN §5.1/§5.2).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Cell size and yaw steps used by <see cref="PlacementGrid"/>.
    /// </summary>
    /// <remarks>
    /// CELL CENTRE CONVENTION: a cell centre sits on an integer multiple of <see cref="CellSizeMeters"/>,
    /// so cell 0 is centred on the world origin and spans [-1.5, +1.5] at the default 3 m. Snapping is
    /// therefore <c>round(coordinate / cellSize) * cellSize</c>, never an offset lattice.
    /// </remarks>
    public readonly struct PlacementGridTuning
    {
        public const float DefaultCellSizeMeters = 3f;
        public const float DefaultStructuralYawStepDegrees = 90f;
        public const float DefaultFreeYawStepDegrees = 15f;

        public readonly float CellSizeMeters;
        public readonly float StructuralYawStepDegrees;
        public readonly float FreeYawStepDegrees;

        public PlacementGridTuning(float cellSizeMeters, float structuralYawStepDegrees, float freeYawStepDegrees)
        {
            if (!IsUsable(cellSizeMeters))
            {
                throw new ArgumentOutOfRangeException(nameof(cellSizeMeters), "Cell size must be a finite value above zero.");
            }

            if (!IsUsable(structuralYawStepDegrees) || structuralYawStepDegrees > 360f)
            {
                throw new ArgumentOutOfRangeException(nameof(structuralYawStepDegrees), "Structural yaw step must be in (0, 360].");
            }

            if (!IsUsable(freeYawStepDegrees) || freeYawStepDegrees > 360f)
            {
                throw new ArgumentOutOfRangeException(nameof(freeYawStepDegrees), "Free yaw step must be in (0, 360].");
            }

            CellSizeMeters = cellSizeMeters;
            StructuralYawStepDegrees = structuralYawStepDegrees;
            FreeYawStepDegrees = freeYawStepDegrees;
        }

        /// <summary>The PLAN values: 3 m cells, 90° structural and 15° free yaw steps.</summary>
        public static PlacementGridTuning Default =>
            new PlacementGridTuning(
                DefaultCellSizeMeters,
                DefaultStructuralYawStepDegrees,
                DefaultFreeYawStepDegrees);

        private static bool IsUsable(float value) =>
            value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
