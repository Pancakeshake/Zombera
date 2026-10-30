// Pure 3 m XZ lattice and yaw quantisation (PLAN §5.1/§5.2). No UnityEngine dependency.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Snaps a candidate piece onto the placement lattice. Structural pieces (Grid3m/Socket) snap their
    /// XZ to the 3 m cell centre and their yaw to 90°; free pieces keep their XZ and snap yaw to 15°.
    /// </summary>
    /// <remarks>
    /// Cell centres are multiples of <see cref="PlacementGridTuning.CellSizeMeters"/> (see the tuning
    /// type's remarks). Half-step midpoints round AWAY FROM ZERO so a value can never straddle two cells
    /// depending on the platform's default banker's rounding.
    /// </remarks>
    public readonly struct PlacementGrid
    {
        public readonly PlacementGridTuning Tuning;

        public PlacementGrid(PlacementGridTuning tuning)
        {
            Tuning = tuning;
        }

        public static PlacementGrid Default => new PlacementGrid(PlacementGridTuning.Default);

        public float CellSizeMeters => Tuning.CellSizeMeters;

        /// <summary>True when the kind uses the 3 m XZ lattice (Grid3m or Socket).</summary>
        public static bool UsesGrid(SnapKind kind) => kind == SnapKind.Grid3m || kind == SnapKind.Socket;

        /// <summary>Nearest cell centre for one horizontal coordinate.</summary>
        public float SnapCoordinate(float coordinate)
        {
            var cells = RoundHalfAwayFromZero(coordinate / Tuning.CellSizeMeters);
            return cells * Tuning.CellSizeMeters;
        }

        /// <summary>Snaps X and Z to the lattice and leaves Y (the terrain sample) untouched.</summary>
        public Vec3 SnapXZ(Vec3 position) =>
            new Vec3(SnapCoordinate(position.X), position.Y, SnapCoordinate(position.Z));

        /// <summary>Quantises a yaw to the nearest multiple of <paramref name="stepDegrees"/>, wrapped into [0, 360).</summary>
        public float SnapYaw(float yawDegrees, float stepDegrees)
        {
            if (!(stepDegrees > 0f) || stepDegrees > 360f || float.IsNaN(stepDegrees) || float.IsInfinity(stepDegrees))
            {
                throw new ArgumentOutOfRangeException(nameof(stepDegrees), "Yaw step must be in (0, 360].");
            }

            var steps = RoundHalfAwayFromZero(yawDegrees / stepDegrees);
            return NormalizeYaw(steps * stepDegrees);
        }

        /// <summary>The configured yaw step for a snap kind: 90° structural, 15° free/house.</summary>
        public float YawStepFor(SnapKind kind)
        {
            switch (kind)
            {
                case SnapKind.Grid3m:
                case SnapKind.Socket:
                    return Tuning.StructuralYawStepDegrees;
                case SnapKind.Free15:
                case SnapKind.HouseFace:
                case SnapKind.HouseOpening:
                    return Tuning.FreeYawStepDegrees;
                default:
                    return Tuning.FreeYawStepDegrees;
            }
        }

        public float SnapYawFor(float yawDegrees, SnapKind kind) => SnapYaw(yawDegrees, YawStepFor(kind));

        /// <summary>Snaps a pose: XZ only for grid kinds, yaw per kind, Y always preserved.</summary>
        public PiecePose Snap(PiecePose pose, SnapKind kind)
        {
            var position = UsesGrid(kind) ? SnapXZ(pose.Position) : pose.Position;
            return new PiecePose(position, SnapYawFor(pose.YawDegrees, kind));
        }

        /// <summary>Convenience overload that reads the snap kind off a catalogue row.</summary>
        public PiecePose Snap(BuildPieceDef def, PiecePose pose)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return Snap(pose, def.SnapKind);
        }

        /// <summary>Wraps a yaw into [0, 360); 360 and -0 collapse to exactly 0.</summary>
        public static float NormalizeYaw(float yawDegrees)
        {
            var wrapped = yawDegrees % 360f;
            if (wrapped < 0f)
            {
                wrapped += 360f;
            }

            if (wrapped >= 360f || wrapped == 0f)
            {
                return 0f;
            }

            return wrapped;
        }

        private static float RoundHalfAwayFromZero(float value) =>
            value >= 0f ? MathF.Floor(value + 0.5f) : MathF.Ceiling(value - 0.5f);

        public override string ToString() =>
            string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "grid {0:0.###} m / {1:0.###}° / {2:0.###}°",
                Tuning.CellSizeMeters,
                Tuning.StructuralYawStepDegrees,
                Tuning.FreeYawStepDegrees);
    }
}
