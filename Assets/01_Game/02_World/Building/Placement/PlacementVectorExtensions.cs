// Conversions between the pure core's Vec2/Vec3 and UnityEngine's vectors. Kept next to the host because
// Zombera.Core owns the pure types and must stay UnityEngine-free.
using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Placement
{
    internal static class PlacementVectorExtensions
    {
        public static Vector3 ToVector3(this Vec3 value) => new Vector3(value.X, value.Y, value.Z);

        public static Vec3 ToVec3(this Vector3 value) => new Vec3(value.x, value.y, value.z);
    }
}
