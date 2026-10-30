// Pure world-AABB arithmetic for tunnel floor meshes.
//
// WHY THIS EXISTS. TunnelRuntimeRegistry.CollectFloorsIntersecting used to decide intersection with
// Collider.bounds, and that property is EMPTY for a collider on an inactive GameObject or on a disabled
// collider (Unity reports a zero-size bounds at the origin rather than the mesh it still holds). A tunnel
// root is switched off by tile content streaming, so an inactive tunnel floor stopped intersecting any tile
// away from the origin and a later bake dropped it from the NavMesh. The floor is still registered at
// placement (TunnelMeshPlacer), so the right bounds are computable: the MESH's own local bounds through the
// collider's transform, as the eight transformed corners.
//
// WHY IT IS PURE. No UnityEngine, no UnityEditor: floats in, floats out. The offline NUnitLite host
// (artifacts/navmesh-fix/stage-c5/tests) links this one file and pins the corner math, so a rotated or
// scaled mesh AABB - and the "an inactive collider's bounds were empty" case - are testable without a scene,
// a NavMesh or an editor.
//
// WHY THE MATRIX IS 16 FLOATS. Matrix4x4's OWN index order, not row-major: m[0]=m00, m[1]=m10, m[4]=m01,
// m[12]=m03. The caller fills the array with the same indexer, so a transpose mistake cannot enter here.
//
// WHY A NULL/SHORT MATRIX IS IDENTITY. A missing matrix then yields the mesh's local AABB instead of a point
// at the origin: a caller bug shows up as "unrotated", never as "no floor".

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The pure corner math that turns a mesh's local bounds into the world AABB a tile bake must test.
    /// </summary>
    /// <remarks>
    ///     A caller with Unity types converts its <c>Bounds</c> and <c>Matrix4x4</c> to floats on the way in
    ///     and back on the way out. Keeping the decision here is what lets the offline tests exercise the exact
    ///     arithmetic the registry runs.
    /// </remarks>
    public static class TunnelFloorBoundsRules
    {
        /// <summary>
        ///     World AABB of a local box (centre + size) through a 4x4 matrix, as the min/max of its eight
        ///     transformed corners.
        /// </summary>
        /// <param name="centerX">Local bounds centre on x.</param>
        /// <param name="centerY">Local bounds centre on y.</param>
        /// <param name="centerZ">Local bounds centre on z.</param>
        /// <param name="sizeX">Local bounds size on x; the sign is ignored.</param>
        /// <param name="sizeY">Local bounds size on y; the sign is ignored.</param>
        /// <param name="sizeZ">Local bounds size on z; the sign is ignored.</param>
        /// <param name="matrix16">
        ///     <c>Matrix4x4</c>'s own column-major order (<c>m[0]=m00, m[1]=m10, m[4]=m01, m[12]=m03</c>). A
        ///     null or short array is treated as identity.
        /// </param>
        /// <param name="minX">World AABB min on x.</param>
        /// <param name="minY">World AABB min on y.</param>
        /// <param name="minZ">World AABB min on z.</param>
        /// <param name="maxX">World AABB max on x.</param>
        /// <param name="maxY">World AABB max on y.</param>
        /// <param name="maxZ">World AABB max on z.</param>
        /// <returns>
        ///     False when the local bounds are not finite (a broken mesh), so the caller skips the floor rather
        ///     than propagating NaN into an intersection test.
        /// </returns>
        public static bool TryComputeWorldAabb(
            float centerX, float centerY, float centerZ,
            float sizeX, float sizeY, float sizeZ,
            float[] matrix16,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            minX = 0f;
            minY = 0f;
            minZ = 0f;
            maxX = 0f;
            maxY = 0f;
            maxZ = 0f;

            if (!IsFinite(centerX) || !IsFinite(centerY) || !IsFinite(centerZ)
                || !IsFinite(sizeX) || !IsFinite(sizeY) || !IsFinite(sizeZ))
            {
                return false;
            }

            // Identity is the fallback: the corners still carry the centre, so a missing matrix produces the
            // local AABB instead of a point at the origin.
            var m00 = 1f; var m10 = 0f; var m20 = 0f;
            var m01 = 0f; var m11 = 1f; var m21 = 0f;
            var m02 = 0f; var m12 = 0f; var m22 = 1f;
            var m03 = 0f; var m13 = 0f; var m23 = 0f;

            if (matrix16 != null && matrix16.Length >= 16)
            {
                m00 = matrix16[0]; m10 = matrix16[1]; m20 = matrix16[2];
                m01 = matrix16[4]; m11 = matrix16[5]; m21 = matrix16[6];
                m02 = matrix16[8]; m12 = matrix16[9]; m22 = matrix16[10];
                m03 = matrix16[12]; m13 = matrix16[13]; m23 = matrix16[14];
            }

            var extentX = Abs(sizeX) * 0.5f;
            var extentY = Abs(sizeY) * 0.5f;
            var extentZ = Abs(sizeZ) * 0.5f;

            var aabb = new WorldAabb();
            aabb.Reset();

            for (var corner = 0; corner < 8; corner++)
            {
                var localX = centerX + ((corner & 1) == 0 ? -extentX : extentX);
                var localY = centerY + ((corner & 2) == 0 ? -extentY : extentY);
                var localZ = centerZ + ((corner & 4) == 0 ? -extentZ : extentZ);

                aabb.Include(
                    m00 * localX + m01 * localY + m02 * localZ + m03,
                    m10 * localX + m11 * localY + m12 * localZ + m13,
                    m20 * localX + m21 * localY + m22 * localZ + m23);
            }

            minX = aabb.MinX;
            minY = aabb.MinY;
            minZ = aabb.MinZ;
            maxX = aabb.MaxX;
            maxY = aabb.MaxY;
            maxZ = aabb.MaxZ;
            return true;
        }

        /// <summary>Min/max accumulator for the eight transformed corners.</summary>
        /// <remarks>
        ///     A struct with methods rather than six ref locals: the corner loop then reads as one call and the
        ///     six comparisons live in one small method instead of inflating the public entry point's complexity.
        /// </remarks>
        private struct WorldAabb
        {
            public float MinX;
            public float MinY;
            public float MinZ;
            public float MaxX;
            public float MaxY;
            public float MaxZ;

            public void Reset()
            {
                MinX = MinY = MinZ = float.PositiveInfinity;
                MaxX = MaxY = MaxZ = float.NegativeInfinity;
            }

            public void Include(float x, float y, float z)
            {
                if (x < MinX) MinX = x;
                if (x > MaxX) MaxX = x;
                if (y < MinY) MinY = y;
                if (y > MaxY) MaxY = y;
                if (z < MinZ) MinZ = z;
                if (z > MaxZ) MaxZ = z;
            }
        }

        private static float Abs(float value) => value < 0f ? -value : value;

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
