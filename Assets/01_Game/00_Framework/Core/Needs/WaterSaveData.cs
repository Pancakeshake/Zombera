// JsonUtility-compatible water save: the resolved shut-off day, vessel levels by id, and fuel by house.
using System;

namespace Zombera.Needs
{
    [Serializable]
    public sealed class WaterSaveData
    {
        public bool hasShutoffDay;
        public int shutoffDay;
        public WaterLevelSaveData[] levels;
        public WaterFuelSaveData[] fuel;

        public static int ResolveShutoffDay(WaterSaveData save, int worldSeed)
        {
            if (save != null && save.hasShutoffDay)
            {
                return save.shutoffDay;
            }

            return ShutoffRules.DayFor(worldSeed);
        }
    }

    [Serializable]
    public sealed class WaterLevelSaveData
    {
        public long id;
        public string houseKey;
        public float water;
    }

    [Serializable]
    public sealed class WaterFuelSaveData
    {
        public string houseKey;
        public float units;
    }
}
