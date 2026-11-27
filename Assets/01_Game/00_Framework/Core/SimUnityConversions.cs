// SimUnityConversions.cs — Zero-allocation boundary conversions between UnityEngine math and Zombera.Sim math.

using UnityEngine;
using Zombera.Sim;

namespace Zombera.Core
{
    public static class SimUnityConversions
    {
        public static SimVec3 ToSim(this Vector3 v) => new SimVec3(v.x, v.y, v.z);
        public static Vector3 ToUnity(this SimVec3 v) => new Vector3(v.x, v.y, v.z);
        public static SimVec2 ToSim(this Vector2 v) => new SimVec2(v.x, v.y);
        public static Vector2 ToUnity(this SimVec2 v) => new Vector2(v.x, v.y);
    }
}
