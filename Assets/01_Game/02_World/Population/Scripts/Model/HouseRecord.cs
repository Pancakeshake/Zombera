using System;

namespace Zombera.World.Population
{
    /// <summary>Archetype family, from the exported house archetype name's prefix.</summary>
    public enum HouseKind
    {
        Residential = 0,
        Commercial = 1,
        Industrial = 2,
        CityCore = 3,
        Civic = 4,
        Other = 5,
        Apartment = 6
    }

    /// <summary>One lot from the city-house export, or one synthesised lot along a road frontage.</summary>
    public struct HouseRecord
    {
        /// <summary>Export id, e.g. <c>house-13</c> or <c>unregistered-18013918</c>.</summary>
        /// <remarks>
        ///     LIVE id only: a registered house's suffix is a registration-order counter, so it changes between
        ///     sessions. Never sort, key a save or break a tie by this value; use <see cref="StableKey" />.
        /// </remarks>
        public string Id;

        /// <summary>
        ///     Stable identity across sessions: position quantised to 0.1 m plus the archetype, exactly the format
        ///     of <c>Zombera.Interiors.HouseOwnershipStore.BuildStableKey</c> (<see cref="HouseStableKeys.Build" />
        ///     is the model-side copy, because this assembly cannot reference the Interiors assembly). Filled by
        ///     the house source; the offline export fills it from position + archetype the same way.
        /// </summary>
        public string StableKey;

        /// <summary>City id this lot was assigned to by <c>CityGrouping</c>.</summary>
        public string SettlementId;

        /// <summary>Raw export archetype, e.g. <c>Commercial_Shop_6x4</c>.</summary>
        public string Archetype;

        public HouseKind Kind;
        public float X;
        public float Z;
        public float YawDegrees;
        public float FootprintX;
        public float FootprintZ;
        public int Storeys;
        public float DoorX;
        public float DoorZ;
        public bool Registered;

        /// <summary>
        ///     True when this lot belongs to the player or a faction, so it holds no NPC family. Set from the house
        ///     layer at seed time (and updated by <see cref="PopulationStore.OnHouseOwnershipChanged" />); generation
        ///     never creates a household for an owned house.
        /// </summary>
        public bool OwnedByPlayer;

        /// <summary>
        ///     Resident bedrooms the generator resolved for this house (plan value, fallback, or apartment bedroom
        ///     slots), or 0 when it was never generated. The wealth policy divides the floor area by this count.
        ///     Derived, never saved.
        /// </summary>
        public int Bedrooms;

        /// <summary>
        ///     Apartment units in the building, or 0 to derive them from the floor area. Read only when
        ///     <see cref="Kind" /> is <see cref="HouseKind.Apartment" />, which no exported archetype is yet.
        /// </summary>
        public int ApartmentUnits;

        /// <summary>Bedrooms per apartment unit, or 0 to take the plan value (default 2). Apartments only.</summary>
        public int ApartmentBedroomsPerUnit;

        public bool Residential => HouseArchetypes.IsResidential(Kind);
        public float Area => Math.Max(1f, FootprintX) * Math.Max(1f, FootprintZ);
        public float FloorArea => Area * Math.Max(1, Storeys);
    }

    /// <summary>City centre and house bounding box, with the road-connectivity key it came from.</summary>
    public struct SettlementRecord
    {
        public string Id;
        public string Name;

        /// <summary>
        ///     True for a site the house source names (an authored region site or a built city site); only named
        ///     sites own a rectangle for <see cref="PopulationCityAssembler" /> to assign houses by.
        /// </summary>
        public bool Named;

        /// <summary>sim2d <c>CityConnectivity</c> road key, or -1 for a spatial cluster.</summary>
        public int RoadKey;

        public float CenterX;
        public float CenterZ;
        public float HalfExtentX;
        public float HalfExtentZ;
    }

    /// <summary>
    ///     The model-side stable house identity. Kept in step with
    ///     <c>Zombera.Interiors.HouseOwnershipStore.BuildStableKey</c> (same 0.1 m quantisation, same
    ///     <c>x:y:z|archetype</c> layout): the population model is Unity-free and cannot reference the Interiors
    ///     assembly, so the two implementations are documented twins.
    /// </summary>
    public static class HouseStableKeys
    {
        /// <summary>Exactly <c>HouseOwnershipStore.BuildStableKey</c>'s format for a world position and archetype.</summary>
        public static string Build(float x, float y, float z, string archetype)
        {
            return Quantise(x) + ":" + Quantise(y) + ":" + Quantise(z) + "|" + (archetype ?? string.Empty);
        }

        /// <summary>The record's filled key, or the same key derived from its geometry when a source left it blank.</summary>
        public static string Of(in HouseRecord house)
        {
            if (!string.IsNullOrEmpty(house.StableKey)) return house.StableKey;
            return Build(house.X, 0f, house.Z, house.Archetype);
        }

        /// <summary>
        ///     Deterministic ordinal order for a stable-key tie-break: key first, then geometry, so a source that
        ///     left the key blank still cannot fall back to the live registration-order id.
        /// </summary>
        public static int Compare(in HouseRecord a, in HouseRecord b)
        {
            var byKey = string.CompareOrdinal(Of(a), Of(b));
            if (byKey != 0) return byKey;
            var byX = a.X.CompareTo(b.X);
            if (byX != 0) return byX;
            var byZ = a.Z.CompareTo(b.Z);
            if (byZ != 0) return byZ;
            var byYaw = a.YawDegrees.CompareTo(b.YawDegrees);
            if (byYaw != 0) return byYaw;
            var byFootprintX = a.FootprintX.CompareTo(b.FootprintX);
            if (byFootprintX != 0) return byFootprintX;
            var byFootprintZ = a.FootprintZ.CompareTo(b.FootprintZ);
            if (byFootprintZ != 0) return byFootprintZ;
            var byStoreys = a.Storeys.CompareTo(b.Storeys);
            if (byStoreys != 0) return byStoreys;
            var byKind = a.Kind.CompareTo(b.Kind);
            return byKind != 0 ? byKind : string.CompareOrdinal(a.Archetype, b.Archetype);
        }

        private static int Quantise(float value)
        {
            return (int)Math.Round(value * 10.0, MidpointRounding.AwayFromZero);
        }
    }

    public static class HouseArchetypes
    {
        public static HouseKind Classify(string archetype)
        {
            if (string.IsNullOrEmpty(archetype)) return HouseKind.Other;
            if (StartsWith(archetype, HouseOccupancy.ApartmentArchetypePrefix)) return HouseKind.Apartment;
            if (StartsWith(archetype, "Residential")) return HouseKind.Residential;
            if (StartsWith(archetype, "Commercial")) return HouseKind.Commercial;
            if (StartsWith(archetype, "Industrial")) return HouseKind.Industrial;
            if (StartsWith(archetype, "CityCore")) return HouseKind.CityCore;
            if (StartsWith(archetype, "Hospital")) return HouseKind.Civic;
            return HouseKind.Other;
        }

        /// <summary>A flat is housing: it gets residents, but no workplaces of its own.</summary>
        public static bool IsResidential(HouseKind kind)
        {
            return kind == HouseKind.Residential || kind == HouseKind.Apartment;
        }

        public static string KindName(HouseKind kind)
        {
            switch (kind)
            {
                case HouseKind.Residential: return "residential";
                case HouseKind.Commercial: return "commercial";
                case HouseKind.Industrial: return "industrial";
                case HouseKind.CityCore: return "citycore";
                case HouseKind.Civic: return "civic";
                case HouseKind.Apartment: return "apartment";
                default: return "other";
            }
        }

        private static bool StartsWith(string value, string prefix)
        {
            return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}
