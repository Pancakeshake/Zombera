using System;

namespace Zombera.Inventory
{
    /// <summary>Unity-free mirror of the v1 <c>Vector3</c> fields inside a saved container.</summary>
    [Serializable]
    public sealed class V1Position
    {
        public float x;
        public float y;
        public float z;
    }
}
