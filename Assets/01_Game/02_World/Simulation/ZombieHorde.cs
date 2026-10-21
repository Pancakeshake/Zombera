#region

using System;
using UnityEngine;

#endregion

namespace Zombera.World.Simulation
{
    /// <summary>
    ///     Abstract zombie horde: a population and a place, with no GameObjects behind it.
    /// </summary>
    /// <remarks>
    ///     EXTRACTED FROM HordeManager.cs so that file stays under the 500-line limit (AGENTS.md section 2,
    ///     "extract data structures"). This is a plain <see cref="SerializableAttribute" /> class serialized
    ///     inside <c>Region.zombieHordes</c>, NOT a <c>MonoBehaviour</c>, so moving it into its own file changes
    ///     no serialized data - Unity keys serialization on the class name, not on the file name.
    /// </remarks>
    [Serializable]
    public sealed class ZombieHorde
    {
        public int hordeId;
        public string regionId;
        [Min(0)] public int population = 10;
        [Range(0f, 1f)] public float aggression = 0.6f;
        public Vector3 worldPosition;
    }
}
