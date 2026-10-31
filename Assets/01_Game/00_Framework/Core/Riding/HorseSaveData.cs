// Scope: one persisted horse row. Plain floats, so the mapper and its tests stay Unity-free.
using System;

namespace Zombera.Core
{
    /// <summary>
    ///     One horse in a save. Positions are stored as explicit components rather than a
    ///     <c>Vector3</c> so this DTO and its mapper can compile outside Unity.
    /// </summary>
    [Serializable]
    public sealed class HorseSaveData
    {
        public string id = string.Empty;
        public float x;
        public float y;
        public float z;
        public float yaw;
        public float health;
        public float stamina;
        public bool owned;
        public string kind = string.Empty;
    }
}
