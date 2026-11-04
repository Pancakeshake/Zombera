// JsonUtility-compatible save shape for FarmField; these field names are part of the save contract.
using System;
using System.Collections.Generic;

namespace Zombera.Farming
{
    [Serializable]
    public sealed class FarmSaveData
    {
        public List<FarmPlotSaveData> plots = new List<FarmPlotSaveData>();
    }

    [Serializable]
    public sealed class FarmPlotSaveData
    {
        public long plotId;
        public string cropId;
        public double growthHours;
        public double wetUntilHours;
        public double lastUpdatedHours;
    }
}
