#region

using UnityEngine;

#endregion

namespace Zombera.Core.Simulation
{
    /// <summary>
    ///     Decides how much simulation an agent needs from how far it sits from the player, so distant work can run
    ///     on a longer cadence instead of every frame.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY A CADENCE AND NOT A DESPAWN. The world is meant to keep living: a worker two hundred metres away
    ///         must still be walking, looting and building, and a zombie must still be shambling toward the base.
    ///         What none of them must do is re-decide that twenty times a second. Every consumer keeps its own
    ///         state and only asks how long to wait before looking again, so nothing is destroyed, disabled or
    ///         frozen - it is consulted less often. That keeps saves, health, inventories and positions honest at
    ///         every distance, which is the whole point: the player should never be able to tell that a distant
    ///         actor was thinking slowly, only that it is no longer eating the frame.
    ///     </para>
    ///     <para>
    ///         NO SCENE WIRING, AND A SAFE DEFAULT. The focus resolves itself from the main camera on the first
    ///         query of each frame. A driver MonoBehaviour would have to be present in Boot and World, and its
    ///         absence would read as "no throttling" - which looks exactly like working code. With no main camera
    ///         at all the scale is 1, so a missing focus can only ever cost speed, never correctness.
    ///     </para>
    /// </remarks>
    public static class SimulationLod
    {
        /// <summary>Inside this horizontal radius of the focus an agent runs at its full base cadence.</summary>
        public const float NearRadius = 45f;

        /// <summary>Beyond this horizontal radius an agent runs at <see cref="FarScale" />.</summary>
        public const float FarRadius = 140f;

        /// <summary>Cadence multiplier between the two radii.</summary>
        public const float MidScale = 3f;

        /// <summary>Cadence multiplier beyond <see cref="FarRadius" />.</summary>
        public const float FarScale = 8f;

        private static int _focusFrame = -1;
        private static Vector3 _focus;
        private static bool _hasFocus;
        private static Camera _focusCamera;

        /// <summary>The point every agent measures itself against. Falls back to the main camera.</summary>
        public static Vector3 FocusPosition
        {
            get
            {
                RefreshFocus();
                return _focus;
            }
        }

        /// <summary>False when nothing could supply a focus. Consumers must treat that as "run at full rate".</summary>
        public static bool HasFocus
        {
            get
            {
                RefreshFocus();
                return _hasFocus;
            }
        }

        /// <summary>
        ///     Overrides the focus for the remainder of this frame, for a caller that knows better than the camera
        ///     (e.g. the player unit). Cleared automatically on the next frame.
        /// </summary>
        public static void SetFocus(Vector3 worldPosition)
        {
            _focus = worldPosition;
            _hasFocus = true;
            _focusFrame = Time.frameCount;
        }

        /// <summary>Horizontal distance to the focus. Y is ignored: this is about what the player can see.</summary>
        public static float DistanceToFocus(Vector3 worldPosition)
        {
            RefreshFocus();
            if (!_hasFocus) return 0f;

            var dx = worldPosition.x - _focus.x;
            var dz = worldPosition.z - _focus.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        ///     Multiplier for a base tick interval: 1 near the player, <see cref="MidScale" /> and
        ///     <see cref="FarScale" /> further out.
        /// </summary>
        public static float CadenceScale(Vector3 worldPosition)
        {
            var distance = DistanceToFocus(worldPosition);
            if (distance <= NearRadius) return 1f;
            if (distance <= FarRadius) return MidScale;
            return FarScale;
        }

        private static void RefreshFocus()
        {
            if (_focusFrame == Time.frameCount) return;
            _focusFrame = Time.frameCount;

            if (_focusCamera == null) _focusCamera = Camera.main;
            if (_focusCamera == null)
            {
                _hasFocus = false;
                return;
            }

            _focus = _focusCamera.transform.position;
            _hasFocus = true;
        }
    }
}
