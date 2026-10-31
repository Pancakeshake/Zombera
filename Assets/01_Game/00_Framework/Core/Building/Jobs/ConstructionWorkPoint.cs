// Work-point maths for a construction job (PLAN §6.1, §6.2): the nearest point on the footprint
// ring 0.6 m outside the piece, never the centre. Pure XZ geometry, no UnityEngine.
using System;
using Zombera.Jobs;

namespace Zombera.Building
{
    /// <summary>
    /// The ring a builder stands on. The footprint rectangle is expanded by
    /// <see cref="OutsideOffsetMeters"/> and the worker's XZ is clamped onto that expanded boundary;
    /// a worker already inside is pushed to the nearest expanded face. The result is therefore always
    /// outside the piece and can never collapse onto the centre.
    /// </summary>
    public static class ConstructionWorkPoint
    {
        /// <summary>How far outside the footprint the builder stands (PLAN §6.2).</summary>
        public const float OutsideOffsetMeters = 0.6f;

        /// <summary>Arrival radius for a piece: max(x, z) / 2 + 0.6 m (PLAN §6.1).</summary>
        public static float Radius(BuildPieceDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var half = Math.Max(def.FootprintMeters.X, def.FootprintMeters.Z) * 0.5f;
            return half + OutsideOffsetMeters;
        }

        /// <summary>
        /// Nearest point on the piece's expanded footprint boundary to <paramref name="from"/>.
        /// </summary>
        public static JobVec2 NearestRingPoint(BuildPieceDef def, Vec3 groundCentre, float yawDegrees, JobVec2 from)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var halfX = (def.FootprintMeters.X * 0.5f) + OutsideOffsetMeters;
            var halfZ = (def.FootprintMeters.Z * 0.5f) + OutsideOffsetMeters;
            var radians = yawDegrees * (MathF.PI / 180f);
            var cos = MathF.Cos(radians);
            var sin = MathF.Sin(radians);

            // Footprint2D.AxisX = (cos, -sin), AxisZ = (sin, cos); local = (dot(offset, X), dot(offset, Z)).
            var offsetX = from.X - groundCentre.X;
            var offsetZ = from.Z - groundCentre.Z;
            var localX = (offsetX * cos) - (offsetZ * sin);
            var localZ = (offsetX * sin) + (offsetZ * cos);

            localX = Clamp(localX, -halfX, halfX);
            localZ = Clamp(localZ, -halfZ, halfZ);
            PushToNearestFace(ref localX, ref localZ, halfX, halfZ);

            var worldX = groundCentre.X + (localX * cos) + (localZ * sin);
            var worldZ = groundCentre.Z - (localX * sin) + (localZ * cos);
            return new JobVec2(worldX, worldZ);
        }

        /// <summary>
        /// Deterministic ring point for a job spec posted before a builder is known: the nearest ring
        /// point to the footprint centre, which lands on the shorter axis' face.
        /// </summary>
        public static JobVec2 DefaultRingPoint(BuildPieceDef def, Vec3 groundCentre, float yawDegrees) =>
            NearestRingPoint(def, groundCentre, yawDegrees, new JobVec2(groundCentre.X, groundCentre.Z));

        private static void PushToNearestFace(ref float localX, ref float localZ, float halfX, float halfZ)
        {
            var gapX = halfX - MathF.Abs(localX);
            var gapZ = halfZ - MathF.Abs(localZ);
            if (gapX <= 0f || gapZ <= 0f)
            {
                return;
            }

            if (gapX <= gapZ)
            {
                localX = localX >= 0f ? halfX : -halfX;
                return;
            }

            localZ = localZ >= 0f ? halfZ : -halfZ;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
