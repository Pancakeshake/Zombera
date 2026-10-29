// Shared cutaway raycast policy: remembers the instance ids of the colliders behind pieces the interior view
// has hidden, so a click can skip the cut-away ceiling/shell while leaving every layer and enabled state
// untouched (the layer-7 ProxyShellBlocker is a NavMesh bake input). Also carries the focused storey's
// footprint and floor height so a hit can be pulled from a hidden ceiling down to the ground-floor NavMesh.
// Pure C# (no UnityEngine types) so the offline cutaway tests link this file directly.

using System.Collections.Generic;

namespace Zombera.Interiors
{
    public static class HouseCutawayRaycastFilter
    {
        private static readonly HashSet<int> _cutAway = new();

        private static float _minX;
        private static float _maxX;
        private static float _minZ;
        private static float _maxZ;
        private static float _focusFloorY;
        private static bool _hasFocus;

        /// <summary>Number of colliders the cutaway currently hides.</summary>
        public static int CutAwayCount => _cutAway.Count;

        /// <summary>True while a cutaway house is focused and <see cref="TryGetFocusFloor" /> can answer.</summary>
        public static bool HasFocus => _hasFocus;

        /// <summary>Records one hidden collider. Zero (a missing collider) is ignored.</summary>
        public static void Add(int colliderInstanceId)
        {
            if (colliderInstanceId != 0) _cutAway.Add(colliderInstanceId);
        }

        /// <summary>True when the collider is part of a cut-away piece and a click ray must pass through it.</summary>
        public static bool Contains(int colliderInstanceId) =>
            colliderInstanceId != 0 && _cutAway.Contains(colliderInstanceId);

        /// <summary>Sets the focused house's world XZ footprint and the focus storey's floor height.</summary>
        public static void SetFocus(float minX, float maxX, float minZ, float maxZ, float floorY)
        {
            _minX = minX;
            _maxX = maxX;
            _minZ = minZ;
            _maxZ = maxZ;
            _focusFloorY = floorY;
            _hasFocus = true;
        }

        /// <summary>True when the XZ point lies inside the focused house footprint (grown by nothing).</summary>
        public static bool IsInsideFocus(float x, float z) =>
            _hasFocus && x >= _minX && x <= _maxX && z >= _minZ && z <= _maxZ;

        /// <summary>
        ///     When the point is over the focused house, returns the focus storey's floor height; otherwise
        ///     returns <paramref name="fallbackY" /> so the caller keeps the raw hit.
        /// </summary>
        public static bool TryGetFocusFloor(float x, float z, float fallbackY, out float floorY)
        {
            floorY = fallbackY;
            if (!IsInsideFocus(x, z)) return false;
            floorY = _focusFloorY;
            return true;
        }

        /// <summary>
        ///     Selects the nearest hit whose collider is not cut away. Equivalent to sorting the hits by
        ///     distance and taking the first allowed one, but without sorting or allocating.
        /// </summary>
        public static bool TrySelectNearest(int[] colliderInstanceIds, float[] distances, int count,
            out int selectedIndex)
        {
            selectedIndex = -1;
            if (colliderInstanceIds == null || distances == null) return false;

            var limit = count < colliderInstanceIds.Length ? count : colliderInstanceIds.Length;
            if (limit > distances.Length) limit = distances.Length;

            var nearest = float.MaxValue;
            for (var i = 0; i < limit; i++)
            {
                if (Contains(colliderInstanceIds[i])) continue;

                var distance = distances[i];
                if (distance < 0f || distance >= nearest) continue;

                nearest = distance;
                selectedIndex = i;
            }

            return selectedIndex >= 0;
        }

        /// <summary>Forgets every cut-away collider and the focused footprint.</summary>
        public static void Clear()
        {
            _cutAway.Clear();
            _hasFocus = false;
            _focusFloorY = 0f;
        }
    }
}
