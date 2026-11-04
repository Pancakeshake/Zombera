// JsonUtility-compatible save shape for FarmOrders; these field names are part of the save contract.
using System;
using System.Collections.Generic;

namespace Zombera.Farming
{
    [Serializable]
    public sealed class FarmOrdersSaveData
    {
        public List<FarmOrderSaveData> orders = new List<FarmOrderSaveData>();
    }

    [Serializable]
    public sealed class FarmOrderSaveData
    {
        public long plotId;
        public string cropId;
    }
}
