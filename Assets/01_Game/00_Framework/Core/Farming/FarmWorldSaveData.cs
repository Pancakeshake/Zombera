// JsonUtility-compatible save shape for FarmWorld: the field, the orders, the water network, the herd.
// livestock is left null by old saves, which had no herd at all.
using System;
using Zombera.Needs;

namespace Zombera.Farming
{
    [Serializable]
    public sealed class FarmWorldSaveData
    {
        public FarmSaveData farm = new FarmSaveData();
        public FarmOrdersSaveData orders = new FarmOrdersSaveData();
        public WaterSaveData water = new WaterSaveData();
        public LivestockSaveData livestock;
    }
}
