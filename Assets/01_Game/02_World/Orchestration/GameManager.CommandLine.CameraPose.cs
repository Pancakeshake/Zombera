using System.Globalization;
using UnityEngine;

namespace Zombera.Core
{
    /// <summary>
    ///     The <c>campose</c> probe: pins the measurement camera to an explicit pose so the WORST view becomes a
    ///     repeatable number instead of an anecdote.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS NEEDED AT ALL. Every frame measurement so far came from one camera pose near the player's
    ///         spawn, which sees about 675 of the scene's 126,030 renderers - a close ground-level shot, i.e. close to
    ///         a best case. "Do we hold 60 fps?" cannot be answered from a best case, and moving a camera by hand
    ///         between runs is exactly the kind of variation that has already fabricated results in this repo (the
    ///         pose-dependent 3.4 ms artifact recorded on <c>pincamera</c>).
    ///     </para>
    ///     <para>
    ///         IT DISABLES THE FOLLOW COMPONENT, and that is the whole trick. <c>pincamera</c> can only re-snap the
    ///         follow target; <c>PlayerFollowCamera.LateUpdate</c> would immediately lerp the camera back to its own
    ///         desired pose, so a pose set on the transform alone would silently decay over the sample window and the
    ///         run would measure a pose that drifts. Disabling the component is what makes the pose STICK for the
    ///         whole window.
    ///     </para>
    ///     <para>
    ///         SELF-VERIFYING, like every other probe: the note reports the position, rotation, field of view and
    ///         whether the follow component was disabled, read back AFTER the change. A pose that failed to apply
    ///         would otherwise be indistinguishable from a decisive negative.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        /// <summary>Components disabled by the last <c>campose</c>, so a later probe can restore them.</summary>
        private Behaviour _camposeDisabledFollow;

        /// <summary>
        ///     Applies <c>campose:X,Y,Z,Yaw,Pitch[,Fov]</c> to the display camera. Returns what it read back.
        /// </summary>
        /// <remarks>
        ///     Yaw and pitch are degrees, matching the <c>pos=</c>/<c>rot=</c> the <c>pincamera</c> note already
        ///     prints, so a pose copied out of one run's log can be fed straight back in.
        /// </remarks>
        private string ApplyCameraPose(string value)
        {
            var camera = Zombera.UI.DisplayCameraUtility.FindDisplayCamera();
            if (camera == null) return "NO display camera - nothing was applied";

            if (!TryParseCameraPose(value, out var position, out var rotation, out var fieldOfView, out var error))
                return error;

            // The follow component is disabled BEFORE the pose is set. Order matters: it runs in LateUpdate, so
            // setting the pose first would still be overwritten once before the disable took effect on the next frame.
            if (_camposeDisabledFollow == null)
            {
                var follow = camera.GetComponent<Zombera.Characters.PlayerFollowCamera>();
                if (follow != null && follow.enabled)
                {
                    follow.enabled = false;
                    _camposeDisabledFollow = follow;
                }
            }

            camera.transform.SetPositionAndRotation(position, rotation);

            if (fieldOfView > 0f) camera.fieldOfView = fieldOfView;

            return "posed '" + camera.name + "' pos=" + FormatVector(camera.transform.position) +
                   " rot=" + FormatVector(camera.transform.eulerAngles) +
                   " fov=" + camera.fieldOfView.ToString("F1", CultureInfo.InvariantCulture) +
                   " follow=" + (_camposeDisabledFollow != null ? "DISABLED (pose is stable)" : "absent");
        }

        /// <summary>
        ///     Parses <c>X,Y,Z,Yaw,Pitch[,Fov]</c>. Reports the malformed input rather than applying a partial pose.
        /// </summary>
        private static bool TryParseCameraPose(
            string value,
            out Vector3 position,
            out Quaternion rotation,
            out float fieldOfView,
            out string error)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            fieldOfView = -1f;
            error = null;

            if (string.IsNullOrWhiteSpace(value))
            {
                error = "campose needs X,Y,Z,Yaw,Pitch[,Fov] - nothing was applied";
                return false;
            }

            var parts = value.Split(',');
            if (parts.Length < 5)
            {
                error = "campose needs 5 or 6 numbers (X,Y,Z,Yaw,Pitch[,Fov]) but got " + parts.Length +
                        " - nothing was applied";
                return false;
            }

            var numbers = new float[6];
            var count = Mathf.Min(parts.Length, 6);
            for (var i = 0; i < count; i++)
            {
                if (float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out numbers[i]))
                    continue;

                error = "campose could not parse '" + parts[i].Trim() + "' as a number - nothing was applied";
                return false;
            }

            position = new Vector3(numbers[0], numbers[1], numbers[2]);
            rotation = Quaternion.Euler(numbers[4], numbers[3], 0f);
            if (count >= 6) fieldOfView = numbers[5];
            return true;
        }

        private static string FormatVector(Vector3 vector) =>
            "(" + vector.x.ToString("F1", CultureInfo.InvariantCulture) + ", " +
            vector.y.ToString("F1", CultureInfo.InvariantCulture) + ", " +
            vector.z.ToString("F1", CultureInfo.InvariantCulture) + ")";

        /// <summary>
        ///     Applies <c>farclip:N</c>: the display camera's far clip plane, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS PROBE EXISTS AND A FOG PROBE WOULD NOT ANSWER THE QUESTION. Fog is a per-pixel operation
        ///         applied to pixels that were already drawn, so no density of it can reduce GPU cost - it only hides
        ///         what was paid for. A shorter far clip removes geometry from the frustum BEFORE it is culled,
        ///         batched and shaded, which makes it the only ambience-shaped change that can move <c>gpuMs</c>. The
        ///         shipped value is 3000 m against a player zoom of 5-20 m, so "how much of what is drawn can
        ///         actually be seen" is the quantity under test.
        ///     </para>
        ///     <para>
        ///         IT TOUCHES THE CAMERA ONLY, deliberately. <c>cheapterrain</c>, <c>basemap</c> and
        ///         <c>treedistance</c> move the terrain's OWN draw ranges, so running this probe alone and then
        ///         composed with them is what attributes the win to the camera cull rather than to the terrain.
        ///         Compose the names BEFORE the one colon - <c>pincamera,cheapterrain,farclip:300</c> - because a
        ///         value runs from the first colon to the end of the list.
        ///     </para>
        ///     <para>
        ///         SELF-VERIFYING, like every other probe: the note prints the previous value, the applied value and
        ///         the camera it landed on, so a far clip that failed to apply cannot read as "geometry is free".
        ///     </para>
        /// </remarks>
        private static string ApplyFarClip(string value)
        {
            var camera = Zombera.UI.DisplayCameraUtility.FindDisplayCamera();
            if (camera == null) return "NO display camera - nothing was applied";

            var far = ParseProbeFloat(value, 300f);
            if (far <= camera.nearClipPlane)
                return "farclip " + Format(far) + " is at or inside nearClipPlane " +
                       Format(camera.nearClipPlane) + " on '" + camera.name + "' - nothing was applied";

            var previous = camera.farClipPlane;
            camera.farClipPlane = far;

            return "farClipPlane " + Format(previous) + " -> " + Format(camera.farClipPlane) +
                   " on '" + camera.name + "'";
        }
    }
}
