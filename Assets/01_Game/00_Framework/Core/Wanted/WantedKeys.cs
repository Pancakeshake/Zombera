// Stable 64-bit keys for wanted perpetrators/observers.
//
// Stealth's ledger keys a live Unit by its instance id, which is not save-stable. The host adapter rewrites
// a unit key to one of these: the player gets a fixed constant and every other unit is a 64-bit-stable hash
// of Unit.UnitId (the GUID the save system already restores with AssignUnitIdForRestore). Person keys are
// left exactly as PerceptionKeys.Person packed them so a data-only observer survives a save unchanged.
namespace Zombera.Wanted
{
    public static class WantedKeys
    {
        /// <summary>The player's fixed perpetrator key; survives save/load and a squad roster reorder.</summary>
        public const long PlayerUnit = 1L;

        /// <summary>PerceptionKeys.Person packs kind 1 in the high 32 bits.</summary>
        public static bool IsPersonKey(long key)
        {
            return (key >> 32) == 1L;
        }

        /// <summary>PerceptionKeys.House packs kind 2 in the high 32 bits.</summary>
        public static bool IsHouseKey(long key)
        {
            return (key >> 32) == 2L;
        }

        /// <summary>PerceptionKeys.Vehicle packs kind 3 in the high 32 bits (the vehicle's stable key below).</summary>
        public static bool IsVehicleKey(long key)
        {
            return (key >> 32) == 3L;
        }

        public static int PersonIdOf(long key)
        {
            return unchecked((int)(key & 0xFFFFFFFFL));
        }

        /// <summary>Stable unit key from the persistent UnitId; unit keys stay in PerceptionKeys.Unit's shape.</summary>
        public static long UnitKey(string unitId)
        {
            uint hash = Hash(unitId);
            return hash <= 1u ? hash + 2u : hash;
        }

        /// <summary>Last-resort key for a unit with no UnitId (or a despawned one); session-stable only.</summary>
        public static long UnitKeyFromInstance(int instanceId)
        {
            uint hash = unchecked((uint)instanceId);
            return hash <= 1u ? hash + 2u : hash;
        }

        /// <summary>FNV-1a over UTF-16 chars; never String.GetHashCode (randomised per process).</summary>
        public static uint Hash(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0u;
            uint hash = 2166136261u;
            for (int i = 0; i < value.Length; i++)
            {
                hash ^= value[i];
                hash *= 16777619u;
            }
            return hash;
        }
    }
}
