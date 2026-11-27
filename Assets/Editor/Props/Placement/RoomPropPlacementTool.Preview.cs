// Controls staging visibility and measures preview prefab depth.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        // ── Plan-view visibility ──────────────────────────────────────────────────────────────────

        /// <summary>Name parts that mark a building group as cover over the rooms below it.</summary>
        private static readonly string[] s_CoverTokens = { "roof", "ceiling" };

        /// <summary>Every cover object hidden by <see cref="HideRoofAndCeiling"/>, so it can be undone.</summary>
        private static readonly List<GameObject> _hiddenCovers = new(8);

        /// <summary>
        ///     Hides the staged building's roof and ceiling, so a plan view shows the rooms rather than the
        ///     underside of a roof.
        /// </summary>
        /// <returns>How many cover groups were hidden.</returns>
        /// <remarks>
        ///     <para>
        ///     WHY THIS IS NEEDED AT ALL. "Frame In Scene" looks straight down, and a generated building
        ///     ships WITH its roof and ceilings — so a top-down view of a correctly framed room is a picture
        ///     of a roof. Measured: the first top-down capture came out as uniform roof surface, twice, once
        ///     even after the framing was widened to fit the whole room.
        ///     </para>
        ///     <para>
        ///     THIS SETS ACTIVE FLAGS ON SCENE OBJECTS; it deletes nothing. The staged instance is a scene
        ///     object in the Prop Studio, not the prefab asset, so <see cref="ShowRoofAndCeiling"/> can put
        ///     every flag back and the prefab on disk is never touched.
        ///     </para>
        ///     <para>
        ///     Matched on the OUTERMOST group whose name says roof or ceiling, then its whole subtree, so
        ///     one name rule covers a group of roof pieces rather than needing every child listed.
        ///     </para>
        /// </remarks>
        public static int HideRoofAndCeiling(Session session)
        {
            ShowRoofAndCeiling();
            if (session?.Root == null)
                return 0;

            var transforms = session.Root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t.gameObject == session.Root || !IsCover(t.name) || !t.gameObject.activeSelf)
                    continue;

                // Only the outermost match: hiding a roof implies hiding the pieces inside it, and hiding
                // each child too would fill the undo list with redundant entries.
                if (t.parent != null && t.parent != session.Root.transform && IsCover(t.parent.name))
                    continue;

                t.gameObject.SetActive(false);
                _hiddenCovers.Add(t.gameObject);
            }

            Debug.Log($"[PropPlacement] Hid {_hiddenCovers.Count} roof/ceiling group(s) for the plan view.");
            return _hiddenCovers.Count;
        }

        /// <summary>Restores every object <see cref="HideRoofAndCeiling"/> hid.</summary>
        public static int ShowRoofAndCeiling()
        {
            var shown = 0;
            for (var i = 0; i < _hiddenCovers.Count; i++)
            {
                var go = _hiddenCovers[i];
                if (go == null || go.activeSelf)
                    continue;

                go.SetActive(true);
                shown++;
            }

            _hiddenCovers.Clear();
            return shown;
        }

        private static bool IsCover(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            var lower = name.ToLowerInvariant();
            for (var i = 0; i < s_CoverTokens.Length; i++)
                if (lower.Contains(s_CoverTokens[i]))
                    return true;

            return false;
        }

        /// <summary>
        ///     A role named in a palette, or the enum's default when blank — which reads as "no group", because
        ///     a seat group is only active when the two roles DIFFER. See <c>RoomPlacementRequest.SeatRole</c>.
        /// </summary>
        private static RoomPropRole ParseRole(string name) =>
            !string.IsNullOrEmpty(name) &&
            System.Enum.TryParse<RoomPropRole>(name.Trim(), true, out var role)
                ? role
                : default;

        /// <summary>
        ///     A child's room-local position: its parent's wall, seated from the child's OWN geometry.
        /// </summary>
        /// <remarks>
        ///     The arithmetic lives in <see cref="RoomPropPlacer.ChildRoomLocal"/> so that the placer keeps
        ///     ownership of how a prop is seated, and this only supplies what that needs — the parent's module
        ///     and the child's measured depth. Measuring the child here rather than storing extents in the
        ///     palette means a basin swapped for a deeper one is seated correctly with no data to re-measure;
        ///     it is one <c>GetComponentsInChildren</c> per child per placement.
        /// </remarks>
        private static Vector3 ChildRoomLocal(
            RoomPropPalette palette, in RoomPropPlacement parent, GameObject childPrefab, float height)
        {
            var module = FindModule(palette, parent.Prefab);
            if (!module.IsValid || !TryMeasureDepth(childPrefab, out var minDepth, out var maxDepth))
            {
                // Unmeasurable: keep the parent's pivot rather than placing the child at the origin.
                return new Vector3(parent.Pivot.x, height, parent.Pivot.z);
            }

            return RoomPropPlacer.ChildRoomLocal(parent, module, height, minDepth, maxDepth);
        }

        private static RoomPropModule FindModule(RoomPropPalette palette, string prefabName)
        {
            var modules = palette.BuildModules();
            for (var i = 0; i < modules.Count; i++)
                if (string.Equals(modules[i].Prefab, prefabName, System.StringComparison.Ordinal))
                    return modules[i];

            return default;
        }

        /// <summary>A prefab's own DEPTH extents, local Z — the axis a prop is seated on.</summary>
        private static bool TryMeasureDepth(GameObject prefab, out float minDepth, out float maxDepth)
        {
            minDepth = 0f;
            maxDepth = 0f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var toLocal = prefab.transform.worldToLocalMatrix;
            var any = false;

            for (var i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                // The world bounds projected onto the prefab's local Z, which is exact for an axis-aligned
                // prefab and correct for a rotated one, where the box's own extents would overstate it.
                var bounds = r.bounds;
                var centre = toLocal.MultiplyPoint3x4(bounds.center);
                var half = Mathf.Abs(toLocal.m02) * bounds.extents.x +
                           Mathf.Abs(toLocal.m12) * bounds.extents.y +
                           Mathf.Abs(toLocal.m22) * bounds.extents.z;

                if (!any)
                {
                    minDepth = centre.z - half;
                    maxDepth = centre.z + half;
                    any = true;
                    continue;
                }

                minDepth = Mathf.Min(minDepth, centre.z - half);
                maxDepth = Mathf.Max(maxDepth, centre.z + half);
            }

            return any;
        }

    }
}
#endif
