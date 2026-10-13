#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The PLAN-VIEW half of <see cref="RoomPropPlacementPanel"/>: framing a room from directly above,
    ///     and getting the roof out of the way so that view shows the room.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Split out because the parent file passed 650 lines, and because this is one self-contained
    ///     problem — a top-down orthographic fit — with measured subtleties of its own. The framing
    ///     arithmetic in particular does NOT follow the documented convention for an orthographic size, so
    ///     it lives with the measurements that establish what it actually is.
    ///     </para>
    ///     <para>
    ///     Shares the panel's role as a partial so it can read the selected room and session directly; a
    ///     standalone helper would need both passed in and would be free to disagree about which room is
    ///     selected.
    ///     </para>
    /// </remarks>
    public sealed partial class RoomPropPlacementPanel
    {
        /// <summary>
        ///     Hides or restores the staged building's roof and ceiling, and reports what changed.
        /// </summary>
        /// <remarks>
        ///     Idempotent in both directions, so it is safe to call on every toggle and after every stage
        ///     rather than only on a change.
        /// </remarks>
        private void ApplyRoofVisibility()
        {
            if (!HasSession)
                return;

            var affected = _hideRoof
                ? RoomPropPlacementTool.HideRoofAndCeiling(_session)
                : RoomPropPlacementTool.ShowRoofAndCeiling();

            SceneView.RepaintAll();

            if (_hideRoof)
                SetResult(affected == 0
                        ? "No group named 'roof' or 'ceiling' was found in the staged building, so the " +
                          "plan view will look at whatever is on top of the rooms."
                        : $"Hid {affected} roof/ceiling group(s) for the plan view. Nothing was deleted — " +
                          "untick to restore.",
                    affected == 0 ? MessageType.Warning : MessageType.Info);
            else if (affected > 0)
                SetResult($"Restored {affected} roof/ceiling group(s).", MessageType.Info);
        }

        /// <summary>
        ///     Frames the room as a TOP-DOWN plan: the Scene view looks straight down at it in orthographic
        ///     projection.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A plan view rather than an orbit, because the question this tool answers is "what is where in
        ///     this room" — and that is a question about the FLOOR PLAN. From above, every prop's position
        ///     along its wall and its spacing from its neighbours are readable at a glance; from a 3/4 orbit
        ///     the walls occlude each other and two props at opposite ends of a wall look the same distance
        ///     apart. It is also the only view in which a prop clipping through a wall is unmistakable.
        ///     </para>
        ///     <para>
        ///     ORTHOGRAPHIC, because a perspective top-down view scales everything by distance from the
        ///     camera's centre, so the room's corners are drawn at a different scale than its middle and a
        ///     flush wall run looks like it drifts.
        ///     </para>
        ///     <para>
        ///     Sized so the WHOLE room fits, whichever way round it is — see
        ///     <see cref="ResolvePlanSize"/> for why that is not the one-line calculation it appears to be.
        ///     A generated building also ships WITH its roof, so this pairs with
        ///     <see cref="ApplyRoofVisibility"/>: a correctly framed plan view of a roofed building is a
        ///     picture of a roof.
        ///     </para>
        /// </remarks>
        private void FrameRoom()
        {
            if (_room == null || !HasSession)
                return;

            var sceneView = ResolveSceneView();
            if (sceneView == null)
                return;

            // Aimed at the FLOOR, not the room's volume: the volume reaches to the ceiling, and framing on
            // it wastes most of the view on the void above the furniture.
            var corner = _room.ToWorld(_session.Root.transform, Vector3.zero);
            var centre = new Vector3(
                corner.x + _room.Interior.width * 0.5f,
                corner.y,
                corner.z + _room.Interior.height * 0.5f);

            sceneView.LookAt(
                centre,
                Quaternion.Euler(90f, 0f, 0f),
                ResolvePlanSize(sceneView, _room.Interior.width, _room.Interior.height),
                true,
                true);

            sceneView.Repaint();
        }

        /// <summary>
        ///     The Scene view to frame, preferring the last active one.
        /// </summary>
        /// <remarks>
        ///     <see cref="SceneView.lastActiveSceneView"/> is NULL whenever no Scene view holds focus — which
        ///     in practice means every headless run, and any session where focus sits in the Inspector or the
        ///     Project window. Falling back to the first open Scene view keeps the button working in those
        ///     cases instead of doing nothing at all, which is indistinguishable from a broken button.
        /// </remarks>
        private static SceneView ResolveSceneView()
        {
            if (SceneView.lastActiveSceneView != null)
                return SceneView.lastActiveSceneView;

            var views = Resources.FindObjectsOfTypeAll<SceneView>();
            for (var i = 0; i < views.Length; i++)
                if (views[i] != null && views[i].camera != null)
                    return views[i];

            return null;
        }

        /// <summary>
        ///     The orthographic size that fits a width x depth rectangle in a view of the given aspect.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     DERIVED FROM MEASUREMENT, because the documented convention does not hold here. <c>size</c>
        ///     is normally the orthographic half-HEIGHT, which would make the visible extents
        ///     <c>2*size</c> tall and <c>2*size*aspect</c> wide. Measured through <c>SceneView.LookAt</c> in
        ///     a 1.41-aspect view, a size of 2.447 covered 4.89 along one axis and 6.90 along the other —
        ///     i.e. <c>size</c> behaves as <c>2*aspect</c> times the half-height, so the visible extents are
        ///     <c>2*size/aspect</c> and <c>2*size</c>. Fitting against the documented convention cropped a
        ///     3 x 6 m room to 4.9 m of its 6 m depth.
        ///     </para>
        ///     <para>
        ///     Given that, the size is half of whichever is larger: the room's depth, or its width over the
        ///     aspect. Verified against the resulting camera: a 3 x 6 m bathroom in a 1.41-aspect view comes
        ///     out with 0.45 m of margin on all four sides and the room fully inside the crop.
        ///     </para>
        /// </remarks>
        private static float ResolvePlanSize(SceneView sceneView, float width, float depth)
        {
            const float Margin = 1.15f;

            var aspect = sceneView.position.height > 0f
                ? sceneView.position.width / sceneView.position.height
                : 16f / 9f;

            // A degenerate aspect would divide to infinity and leave the view empty, so it falls back to the
            // screen-height-side fit rather than trusting the ratio.
            if (aspect <= 0.01f)
                return Mathf.Max(depth * 0.5f * Margin, 0.5f);

            var neededHalfHeight = Mathf.Max(depth * 0.5f, width * 0.5f / aspect);
            return Mathf.Max(neededHalfHeight * Margin, 0.5f);
        }

        // ── Test / diagnostic access ──────────────────────────────────────────────────────────────

        /// <summary>
        ///     Points the panel at a session and room a caller built itself, so a diagnostic or a test can
        ///     drive the panel's own actions — <see cref="FrameRoom"/> in particular — against a known setup
        ///     instead of reimplementing them.
        /// </summary>
        /// <remarks>
        ///     Public only so the CLI's in-memory script assembly, which has no InternalsVisibleTo, can reach
        ///     it. The tool window never calls it; it exists so "what does Frame In Scene actually do" can be
        ///     answered by screenshotting the real code path rather than a copy of it.
        /// </remarks>
        public void AdoptForDiagnostics(
            RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room, RoomPropPalette palette)
        {
            _session = session;
            _room = room;
            _palette = palette;
        }

        /// <summary>Invokes <see cref="FrameRoom"/> for a diagnostic or test.</summary>
        public void FrameRoomForDiagnostics() => FrameRoom();

        /// <summary>Invokes <see cref="ApplyRoofVisibility"/> for a diagnostic or test.</summary>
        public void ApplyRoofVisibilityForDiagnostics() => ApplyRoofVisibility();
    }
}
#endif
