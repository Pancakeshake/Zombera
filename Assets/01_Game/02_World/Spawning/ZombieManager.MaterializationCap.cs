// ZombieManager.MaterializationCap.cs - O6: resolves the hardware-tiered ZombieCap; the only place that reads UnityEngine.SystemInfo for it.
using UnityEngine;
using Zombera.World.Population;

namespace Zombera.Systems
{
    public sealed partial class ZombieManager
    {
        [Header("Materialization Cap")]
        [SerializeField] [Min(0)]
        [Tooltip("0 = hardware tier (150/260/380/500). Any other value is clamped to [50, 500].")]
        private int _materializationCapOverride;

        private void ApplyMaterializationCap()
        {
            ZombieCap.Configure(MaterializationBudget.Resolve(
                MaterializationBudget.ForHardware(SystemInfo.processorCount, SystemInfo.systemMemorySize, SystemInfo.graphicsMemorySize),
                _materializationCapOverride));
            Debug.Log($"[ZombieManager] Materialization cap {ZombieCap.HardCap} (override {_materializationCapOverride}, cores {SystemInfo.processorCount}, ram {SystemInfo.systemMemorySize} MB, vram {SystemInfo.graphicsMemorySize} MB)");
        }
    }
}
