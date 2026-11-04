// Pure placement-bounds math for the pin route. A pinned footprint is a root-local XZ rectangle;
// placing it means pushing that rectangle through the instance's local-to-world XZ affine, then
// taking its axis-aligned envelope. No UnityEngine dependency, so offline tests can link this file.

namespace Zombera.Interiors
{
    /// <summary>Axis-aligned world XZ bounds produced from a pinned root-local rectangle.</summary>
    public static class HousePlacementPinBoundsXZ
    {
        /// <summary>
        ///     Transforms the four corners of a root-local XZ rectangle by the XZ affine
        ///     (<paramref name="m00" />, <paramref name="m02" />, <paramref name="m03" />,
        ///     <paramref name="m20" />, <paramref name="m22" />, <paramref name="m23" />) and returns the
        ///     envelope. The coefficient names match Unity's <c>Matrix4x4.m00/m02/...</c>.
        /// </summary>
        public static bool TryCompute(
            float widthMeters,
            float depthMeters,
            float centerX,
            float centerZ,
            float m00,
            float m02,
            float m03,
            float m20,
            float m22,
            float m23,
            out float minX,
            out float minZ,
            out float maxX,
            out float maxZ)
        {
            minX = float.PositiveInfinity;
            minZ = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            maxZ = float.NegativeInfinity;

            if (!(widthMeters > 0.01f) || !(depthMeters > 0.01f))
                return false;

            var halfWidth = widthMeters * 0.5f;
            var halfDepth = depthMeters * 0.5f;
            var x0 = centerX - halfWidth;
            var x1 = centerX + halfWidth;
            var z0 = centerZ - halfDepth;
            var z1 = centerZ + halfDepth;

            Encapsulate(x0, z0, m00, m02, m03, m20, m22, m23,
                ref minX, ref minZ, ref maxX, ref maxZ);
            Encapsulate(x0, z1, m00, m02, m03, m20, m22, m23,
                ref minX, ref minZ, ref maxX, ref maxZ);
            Encapsulate(x1, z0, m00, m02, m03, m20, m22, m23,
                ref minX, ref minZ, ref maxX, ref maxZ);
            Encapsulate(x1, z1, m00, m02, m03, m20, m22, m23,
                ref minX, ref minZ, ref maxX, ref maxZ);

            return maxX > minX && maxZ > minZ;
        }

        private static void Encapsulate(
            float x,
            float z,
            float m00,
            float m02,
            float m03,
            float m20,
            float m22,
            float m23,
            ref float minX,
            ref float minZ,
            ref float maxX,
            ref float maxZ)
        {
            // Same arithmetic order as Matrix4x4.MultiplyPoint3x4 for y = 0:
            // x * m00 + 0 * m01 + z * m02 + m03.
            var worldX = m00 * x + m02 * z + m03;
            var worldZ = m20 * x + m22 * z + m23;
            if (worldX < minX) minX = worldX;
            if (worldX > maxX) maxX = worldX;
            if (worldZ < minZ) minZ = worldZ;
            if (worldZ > maxZ) maxZ = worldZ;
        }
    }
}
