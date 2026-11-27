using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Serialized hillside-district tuning (design answer 2026-11-18). The district is built only
    ///     where the ground is steeper than the street grade and no steeper than the building limit.
    /// </summary>
    [System.Serializable]
    public sealed class HillsideDistrictSettings
    {
        [SerializeField] private bool enabled = true;
        [Tooltip("Retaining-wall height. A 12 m wall reads as a cliff; 4 m is a domestic bench.")]
        [SerializeField] private float maximumWallHeightMeters = 4f;

        public bool Enabled => enabled;

        /// <summary>Bench depth is this height divided by the local slope, so the wall reaches it.</summary>
        public float MaximumWallHeightMeters => maximumWallHeightMeters;
    }
}
