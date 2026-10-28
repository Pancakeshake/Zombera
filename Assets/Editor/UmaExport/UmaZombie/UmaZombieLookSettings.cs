// Asset wrapper so the zombie look can be tuned without touching code (§2.1). Holds data only.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     A single tuning asset for the baked UMA zombie look. It has no behaviour: the bake stores the
    ///     colours it needs, and <see cref="UmaZombieLook.ParamsHash" /> fingerprints them into a sidecar.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Zombera/UMA Zombie Look Settings",
        fileName = "UmaZombieLookSettings")]
    public sealed class UmaZombieLookSettings : ScriptableObject
    {
        [SerializeField] private UmaZombieLookParams _look = new();

        /// <summary>The parameters this asset carries; never edited at runtime.</summary>
        public UmaZombieLookParams Look => _look;
    }
}
