// CityOutbreakLookup.cs
// Scope: which city a world position belongs to. It is the assembler's padded-rectangle rule exposed as a query,
// so "inside the city" means exactly the area the assembler used to give that city's houses. Unity-free on
// purpose: the Runtime wrapper (PopulationService.TryGetCityOrdinalAt) and the offline tests both call this.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One city's padded settlement rectangle, keyed by the ordinal the city read API uses.</summary>
    public readonly struct CityOutbreakRegion
    {
        public readonly int CityOrdinal;

        /// <summary>
        ///     The settlement's bounds as the assembler left them: a named site keeps its authored rectangle, a
        ///     spatial cluster keeps the house bounding box the assembler derived for it.
        /// </summary>
        public readonly SettlementRecord Settlement;

        public CityOutbreakRegion(int cityOrdinal, SettlementRecord settlement)
        {
            CityOrdinal = cityOrdinal;
            Settlement = settlement;
        }

        /// <summary>True when the point is inside the rectangle grown by the assembler's edge padding.</summary>
        public bool ContainsPadded(float x, float z)
        {
            return CityOutbreakLookup.ContainsPadded(Settlement, x, z);
        }

        public float CenterDistanceSquared(float x, float z)
        {
            return CityOutbreakLookup.CenterDistanceSquared(Settlement, x, z);
        }
    }

    /// <summary>Pure, allocation-free city lookup shared by the Runtime host and the offline tests.</summary>
    public static class CityOutbreakLookup
    {
        /// <summary>
        ///     The assembler's containment test, with the same padding constant: the rectangle grown by
        ///     <see cref="PopulationCityAssembler.SettlementEdgePaddingMeters" /> on every side.
        /// </summary>
        public static bool ContainsPadded(in SettlementRecord settlement, float x, float z)
        {
            return ContainsPadded(x, z, settlement.CenterX, settlement.CenterZ, settlement.HalfExtentX,
                settlement.HalfExtentZ);
        }

        /// <summary>
        ///     The same padded-rectangle test from the raw bounds a <see cref="PopulationCityView" /> carries, for
        ///     callers (the crowd materialiser) that do not hold a <see cref="SettlementRecord" />.
        /// </summary>
        public static bool ContainsPadded(float x, float z, float centerX, float centerZ, float halfExtentX,
            float halfExtentZ)
        {
            return MathF.Abs(x - centerX)
                       <= halfExtentX + PopulationCityAssembler.SettlementEdgePaddingMeters
                   && MathF.Abs(z - centerZ)
                       <= halfExtentZ + PopulationCityAssembler.SettlementEdgePaddingMeters;
        }

        public static float CenterDistanceSquared(in SettlementRecord settlement, float x, float z)
        {
            var dx = x - settlement.CenterX;
            var dz = z - settlement.CenterZ;
            return dx * dx + dz * dz;
        }

        /// <summary>
        ///     Ordinal of the padded rectangle containing the point, nearest centre winning when several overlap
        ///     (the assembler's tie rule: on an exact tie the earlier region keeps it). False outside every city;
        ///     <paramref name="cityOrdinal" /> is -1 then.
        /// </summary>
        public static bool TryFindNearest(IReadOnlyList<CityOutbreakRegion> regions, float x, float z,
            out int cityOrdinal)
        {
            cityOrdinal = -1;
            if (regions == null) return false;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];
                if (!region.ContainsPadded(x, z)) continue;
                var distance = region.CenterDistanceSquared(x, z);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                cityOrdinal = region.CityOrdinal;
            }

            return cityOrdinal >= 0;
        }
    }
}
