#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>One camera pose on the fixed A/B dolly. Struct so the per-frame path allocates nothing.</summary>
    public readonly struct VfxAbCameraPose
    {
        public readonly Vector3 Position;
        public readonly Vector3 Forward;

        public VfxAbCameraPose(Vector3 position, Vector3 forward)
        {
            Position = position;
            Forward = forward;
        }
    }

    /// <summary>
    ///     The scripted combat scene's fixed camera path: a slow arc around the squad/zombie line, looking at the
    ///     same focus point for both runs. It depends only on capture time, never on the VFX switch. The trig is
    ///     System.Math rather than Mathf/Quaternion so the offline test can evaluate it without Unity ECalls.
    /// </summary>
    public static class VfxAbCameraPath
    {
        public const float Radius = 13f;
        public const float Height = 3.4f;
        public const float ArcPerSecond = 0.045f;
        public const float StartAngle = -0.75f;

        public static VfxAbCameraPose At(float time, Vector3 center)
        {
            var angle = StartAngle + ArcPerSecond * time;
            var x = Math.Sin(angle) * Radius;
            var y = Height + Math.Sin(time * 0.11) * 0.25;
            var z = Math.Cos(angle) * Radius;
            var position = new Vector3(center.x + (float)x, center.y + (float)y, center.z + (float)z);

            var dx = center.x - position.x;
            var dy = center.y + 1.1 - position.y;
            var dz = center.z - position.z;
            var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 0.0001) return new VfxAbCameraPose(position, Vector3.forward);

            var forward = new Vector3((float)(dx / length), (float)(dy / length), (float)(dz / length));
            return new VfxAbCameraPose(position, forward);
        }
    }
}
#endif
