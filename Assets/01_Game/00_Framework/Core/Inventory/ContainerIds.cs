using System;
using System.Globalization;

namespace Zombera.Inventory
{
    public static class ContainerIds
    {
        public static string House(string houseStableKey, int propIndex)
        {
            return "house:" + (houseStableKey ?? string.Empty) + ":" +
                   propIndex.ToString(CultureInfo.InvariantCulture);
        }

        public static string Base(int n)
        {
            return "bld:" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static string Corpse(int n)
        {
            return "corpse:" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static string Drop(int n)
        {
            return "drop:" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static string Evidence(string stationKey)
        {
            return "evidence:" + (stationKey ?? string.Empty);
        }

        public static string Npc(int personId)
        {
            return "npc:" + personId.ToString(CultureInfo.InvariantCulture);
        }

        public static bool TryParse(string containerId, out string prefix, out string tail)
        {
            prefix = string.Empty;
            tail = string.Empty;
            if (string.IsNullOrEmpty(containerId))
            {
                return false;
            }

            var separator = containerId.IndexOf(':');
            if (separator <= 0 || separator >= containerId.Length - 1)
            {
                return false;
            }

            prefix = containerId.Substring(0, separator);
            tail = containerId.Substring(separator + 1);
            return true;
        }
    }
}
