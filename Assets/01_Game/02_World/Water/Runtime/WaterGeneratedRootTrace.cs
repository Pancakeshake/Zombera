using System.Diagnostics;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    ///     Names whoever destroys a generated water root, in the log, at the moment it happens.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Water kept vanishing between pipeline stages while <see cref="WorldWaterSystem.ClearAll"/>
    ///     reported nothing, and the only trace was the system's own warning that a fingerprint still matched while no
    ///     body was tracked. That warning can only say the content is gone by something other than a clear; it cannot
    ///     name what. Hunting callers by inspecting every candidate is how the previous attempt failed.
    ///
    ///     A generated folder is a plain GameObject, so it cannot report its own destruction. This component is
    ///     attached to each folder purely so <c>OnDestroy</c> fires and the stack can be read while the destroying
    ///     call is still on it. In edit mode the water system destroys immediately rather than deferring to the end of
    ///     the frame, which is what makes the caller frame available at all.
    ///
    ///     It is a diagnostic, not a behaviour: removing it changes nothing except the log line. It is attached only
    ///     when the water system's build summary logging is enabled, so a quiet build stays quiet.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class WaterGeneratedRootTrace : MonoBehaviour
    {
        private void OnDestroy()
        {
            UnityEngine.Debug.LogWarning(
                $"[WorldWater] generated root '{name}' was DESTROYED by: {ResolveCaller()}",
                this);
        }

        /// <summary>First stack frame outside this component, as <c>Type.Method</c>.</summary>
        private static string ResolveCaller()
        {
            var frames = new StackTrace(false).GetFrames();
            if (frames == null)
                return "<unknown - no stack>";

            foreach (var frame in frames)
            {
                var method = frame.GetMethod();
                var type = method?.DeclaringType;
                if (type == null || type == typeof(WaterGeneratedRootTrace))
                    continue;
                return type.Name + "." + method.Name;
            }

            return "<unknown - no external frame>";
        }
    }
}
