using System;

namespace Zombera.World.City
{
    /// <summary>
    ///     DisplayNames of the special-site building templates that must stay out of the house
    ///     generator's random template library.
    /// </summary>
    /// <remarks>
    ///     WHY: the editor library filter and A3b's by-name lot lookup read this one list, so special
    ///     buildings reach the city only through their named lot and never through a random pick.
    /// </remarks>
    public static class CitySpecialSiteTemplateNames
    {
        /// <summary>Exact DisplayNames, matched trimmed and case-insensitively.</summary>
        public static readonly string[] Exact =
        {
            "Gas Station",
            "Supermarket",
            "Fire Station",
            "Shopping Mall",
            "Gun Store",
            "Hotel",
            "Hardware Store",
            "Factory",
            "Warehouse",
            "Restaurant",
            "Bank",
            "Office Building",
            "Post Office",
            "Pharmacy",
            "Library",
            "Site Cabins",
            "Construction Frame",
            "Church",
            "Apartment Building",
            "Police Station",
            "Hospital",
            "Prison",
            "High School",
            "Multi-storey Carpark",
            "Gym"
        };

        /// <summary>DisplayName prefixes, matched trimmed and case-insensitively; each ends in a space.</summary>
        public static readonly string[] Prefixes =
        {
            "Camp "
        };

        /// <summary>Returns true when a template DisplayName belongs to a special site.</summary>
        public static bool IsSpecial(string displayName)
        {
            return IsSpecial(displayName, Exact, Prefixes);
        }

        /// <summary>Returns true when a trimmed DisplayName matches an exact name or a prefix.</summary>
        /// <remarks>
        ///     WHY: the names are parameters so the offline test can prove that an empty list includes
        ///     the same DisplayName the real list excludes.
        /// </remarks>
        public static bool IsSpecial(string displayName, string[] exact, string[] prefixes)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return false;

            var trimmed = displayName.Trim();

            if (exact != null)
            {
                for (var i = 0; i < exact.Length; i++)
                {
                    if (string.Equals(trimmed, exact[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            if (prefixes == null)
                return false;

            for (var i = 0; i < prefixes.Length; i++)
            {
                var prefix = prefixes[i];
                if (!string.IsNullOrEmpty(prefix)
                    && trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
