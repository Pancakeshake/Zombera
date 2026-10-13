#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Measures a kitchen module: where its geometry actually is, in its own local frame.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY MEASUREMENT RATHER THAN A TABLE OF PIVOTS. The furniture pack puts each module's pivot at a
    ///     different point inside its own geometry — <c>CabinetA01</c>'s pivot is on its right edge while
    ///     <c>CabinetA02</c>'s is on its left, and a corner unit's geometry reaches 0.23 m BEHIND its origin where
    ///     a plain cabinet's reaches 0.05 m. A run placed from assumed pivots is therefore a run whose modules
    ///     overlap or stand off their wall, and which module does which is not visible in its name.
    ///     </para>
    ///     <para>
    ///     The two numbers a layout needs from a module are its XZ extents — for its width along a run and its
    ///     back reach out from the wall — and its Y range, for sitting it on the floor or on a worktop. All three
    ///     come from one call here.
    ///     </para>
    /// </remarks>
    internal static class KitchenModule
    {
        /// <summary>
        ///     The local-space XZ extents of a prefab's geometry, plus its Y range.
        /// </summary>
        /// <remarks>
        ///     An uninstantiated prefab asset has an identity transform, so its renderer bounds are already in its
        ///     own local space and no matrix conversion is needed. A prefab with no renderer, or whose renderers
        ///     are all degenerate, returns false rather than a zero rect — a zero-width module would otherwise be
        ///     placed silently and leave a hole in the run.
        /// </remarks>
        internal static bool TryMeasure(GameObject prefab, out Rect extentsXZ, out float minY, out float maxY)
        {
            extentsXZ = default;
            minY = 0f;
            maxY = 0f;

            if (prefab == null)
                return false;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var counted = 0;

            for (var i = 0; i < renderers.Length; i++)
            {
                var b = renderers[i].bounds;
                if (b.size == Vector3.zero)
                    continue;

                min = Vector3.Min(min, b.min);
                max = Vector3.Max(max, b.max);
                counted++;
            }

            if (counted == 0)
                return false;

            extentsXZ = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
            minY = min.y;
            maxY = max.y;
            return true;
        }
    }
}
#endif
