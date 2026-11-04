// JsonUtility-compatible save shape for LivestockHerd; these field names are part of the save contract.
using System;
using System.Collections.Generic;

namespace Zombera.Farming
{
    [Serializable]
    public sealed class LivestockSaveData
    {
        public List<LivestockAnimalSaveData> animals = new List<LivestockAnimalSaveData>();
        public List<LivestockPenSaveData> pens = new List<LivestockPenSaveData>();
    }

    [Serializable]
    public sealed class LivestockAnimalSaveData
    {
        public long animalId;
        public string species;
        public long penId;
        public float fedKg;
        public float waterL;
        public double productFraction;
        public double emptySinceHours;
        public double lastUpdatedHours;
    }

    [Serializable]
    public sealed class LivestockPenSaveData
    {
        public long penId;
        public List<LivestockProductSaveData> products = new List<LivestockProductSaveData>();
    }

    [Serializable]
    public sealed class LivestockProductSaveData
    {
        public string itemId;
        public int count;
    }
}
