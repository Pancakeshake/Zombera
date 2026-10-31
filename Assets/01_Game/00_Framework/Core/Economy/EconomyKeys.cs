// Owner-key packing shared with Stealth's PerceptionKeys. Money never invents a second key space.
using System.Globalization;

namespace Zombera.Economy
{
    public static class EconomyKeys
    {
        // MUST equal Zombera.Perception.PerceptionKeys.Person (Stealth):
        // Person kind = 1, packed as (kind << 32) | (uint)id. 0 stays reserved for "clean".
        public static long PersonOwnerKey(int personId)
        {
            return (1L << 32) | (uint)personId;
        }

        // MUST equal Zombera.Perception.PerceptionKeys.Unit (Stealth): Unit kind = 0.
        public static long UnitOwnerKey(int unitId)
        {
            return (0L << 32) | (uint)unitId;
        }

        public static long OwnerKeyFromWalletKey(string walletKey)
        {
            if (string.IsNullOrEmpty(walletKey) || walletKey.Length < 3 || walletKey[1] != ':')
            {
                return 0;
            }

            if (!int.TryParse(
                walletKey.Substring(2),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var id))
            {
                return 0;
            }

            switch (walletKey[0])
            {
                case 'p':
                    return PersonOwnerKey(id);
                case 's':
                    return UnitOwnerKey(id);
                default:
                    return 0;
            }
        }
    }
}
