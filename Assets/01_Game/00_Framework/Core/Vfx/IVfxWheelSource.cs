using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     One vehicle's wheel contribution. Implemented by the vehicle owner (vehicles chat) and registered
    ///     once with <see cref="VfxService.RegisterWheelSource" />; the VFX runtime only reads it on its tick.
    /// </summary>
    public interface IVfxWheelSource
    {
        /// <summary>The vehicle root, used to skip its own colliders during a fallback ground raycast.</summary>
        Transform SourceTransform { get; }

        /// <summary>True when the seated driver is the player, so this vehicle is always in the selected set.</summary>
        bool IsPlayerVehicle { get; }

        /// <summary>False while the body is airborne; no surface effect is emitted then.</summary>
        bool IsGrounded { get; }

        /// <summary>Signed forward speed in metres per second.</summary>
        float ForwardSpeed { get; }

        /// <summary>Midpoint of the rear wheel pair in world space.</summary>
        Vector3 RearWheelCenter { get; }

        /// <summary>Rear-left wheel position in world space. Used only to derive the emitter's facing.</summary>
        Vector3 RearLeftWheel { get; }

        /// <summary>Rear-right wheel position in world space. Used only to derive the emitter's facing.</summary>
        Vector3 RearRightWheel { get; }

        /// <summary>Vehicle facing, used when the two rear wheel positions are unavailable.</summary>
        Quaternion Rotation { get; }

        /// <summary>Ground collider sampled by the vehicle, or null when the vehicle has no sample to share.</summary>
        Collider GroundCollider { get; }

        /// <summary>Ground surface sampled by the vehicle, or <see cref="SurfaceKind.Unknown" /> to let VFX resolve it.</summary>
        SurfaceKind GroundSurface { get; }
    }
}
