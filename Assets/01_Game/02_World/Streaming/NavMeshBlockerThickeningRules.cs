// Pure WORLD-space thickening for NavMesh blocker box sources.
//
// WHY THIS EXISTS. TryBuildBlockerSource's Box branch emits
//     size      = ThickenedBlockerSize(box.size, target.lossyScale)
//     transform = Matrix4x4.TRS(target.TransformPoint(box.center), target.rotation, target.lossyScale)
// so a floor applied to the LOCAL size is multiplied by the transform's scale when Recast voxelises it. Placed
// house instances are scaled in x/z to fit their lot (CityBuildingPrefabFootprintUtility.TryScaleInstanceToLotRect,
// anisotropy up to 1.15), and a scaled fence behaves the same way, so a 0.6 m local floor really became
// 0.6 x lossyScale metres in the world - thicker than intended in one direction and thinner in the other, exactly
// where a wall needs to stay solid.
//
// THE RULE. The thinnest axis is chosen on the WORLD extents |size * scale| (x if x <= y && x <= z, else z if
// z <= y, else y - the pre-c6 tie rule, unchanged), and the floor is applied on that axis in world metres, then
// converted back to a local size so the source transform scales it to exactly the floor. The other axes are
// returned unchanged (absolute, as before). At unit scale this is the pre-c6 result, byte for byte.
//
// WHY IT IS PURE. No UnityEngine, no UnityEngine.AI, no UnityEditor: floats in, floats out. The offline NUnitLite
// host (artifacts/navmesh-fix/stage-c6/tests) links this one file and pins the rule, so a transform mistake is
// caught without a scene, a bake, or an editor.
//
// WHY THE NEAR-ZERO GUARD. floor / |scale| is unbounded as |scale| -> 0, and a degenerate scale means the box has
// no world thickness to preserve; dividing there would emit a six-figure size for a collider nobody can see.
// Below MinUsableScale the local size is returned unchanged.

namespace Zombera.World
{
    /// <summary>
    ///     The pure arithmetic that decides how much a NavMesh blocker box is thickened, in WORLD metres.
    /// </summary>
    /// <remarks>
    ///     A caller with Unity types converts them to floats on the way in and back on the way out. Keeping the
    ///     decision here (rather than in <c>StreamingNavMeshBlockerSources</c>) is what lets the offline tests
    ///     exercise the exact code the bake runs, including the tie rule and the scale guard.
    /// </remarks>
    public static class NavMeshBlockerThickeningRules
    {
        /// <summary>
        ///     The default floor, in world metres, for a caller that has no reason to choose another one.
        /// </summary>
        /// <remarks>
        ///     A parameter is still taken by <see cref="ThickenedSize" /> so the rule can be tested against a
        ///     different floor without changing this constant - but the bake passes this value.
        /// </remarks>
        public const float MinThicknessMeters = 0.6f;

        /// <summary>
        ///     Smallest |scale| on the thin axis that can be divided by. Below this the local size is returned
        ///     unchanged instead of growing without bound.
        /// </summary>
        public const float MinUsableScale = 1e-6f;

        /// <summary>
        ///     Returns the local box size to emit so the thinnest WORLD extent is at least
        ///     <paramref name="minThicknessMeters" />, leaving a box that is already that thick alone.
        /// </summary>
        /// <param name="sizeX">Box size on x, as authored on the collider (sign ignored).</param>
        /// <param name="sizeY">Box size on y, as authored on the collider (sign ignored).</param>
        /// <param name="sizeZ">Box size on z, as authored on the collider (sign ignored).</param>
        /// <param name="scaleX">Transform scale on x, the same value the source transform will apply.</param>
        /// <param name="scaleY">Transform scale on y, the same value the source transform will apply.</param>
        /// <param name="scaleZ">Transform scale on z, the same value the source transform will apply.</param>
        /// <param name="minThicknessMeters">Floor in WORLD metres; the bake passes <see cref="MinThicknessMeters" />.</param>
        /// <param name="thickenedX">Local size to emit on x.</param>
        /// <param name="thickenedY">Local size to emit on y.</param>
        /// <param name="thickenedZ">Local size to emit on z.</param>
        public static void ThickenedSize(
            float sizeX, float sizeY, float sizeZ,
            float scaleX, float scaleY, float scaleZ,
            float minThicknessMeters,
            out float thickenedX, out float thickenedY, out float thickenedZ)
        {
            var localX = Abs(sizeX);
            var localY = Abs(sizeY);
            var localZ = Abs(sizeZ);

            var worldX = localX * Abs(scaleX);
            var worldY = localY * Abs(scaleY);
            var worldZ = localZ * Abs(scaleZ);

            if (worldX <= worldY && worldX <= worldZ)
            {
                thickenedX = ThickenOnThinAxis(localX, scaleX, minThicknessMeters);
                thickenedY = localY;
                thickenedZ = localZ;
                return;
            }

            if (worldZ <= worldY)
            {
                thickenedX = localX;
                thickenedY = localY;
                thickenedZ = ThickenOnThinAxis(localZ, scaleZ, minThicknessMeters);
                return;
            }

            thickenedX = localX;
            thickenedY = ThickenOnThinAxis(localY, scaleY, minThicknessMeters);
            thickenedZ = localZ;
        }

        /// <summary>
        ///     The local length whose world extent is <paramref name="minThicknessMeters" />, or the local length
        ///     itself when it is already at least that large or the scale is too small to divide by.
        /// </summary>
        private static float ThickenOnThinAxis(float localSize, float scale, float minThicknessMeters)
        {
            var magnitude = Abs(scale);
            if (magnitude < MinUsableScale) return localSize;

            var minimumLocalSize = minThicknessMeters / magnitude;

            // "world extent < floor" and "local size < floor/|scale|" are the same test, so comparing locally
            // avoids a rounding step that could thicken a box whose world extent is exactly the floor.
            return localSize > minimumLocalSize ? localSize : minimumLocalSize;
        }

        private static float Abs(float value) => value < 0f ? -value : value;
    }
}
