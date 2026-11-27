using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The design table for settlement scale: hamlet 5-20, village 20-100, town 200-1000,
    ///     city 3000+. The world's own size classes map onto it by role; a Village site whose
    ///     footprint is a lane is a hamlet.
    /// </summary>
    public static class TownScale
    {
        public const int HamletMin = 5;
        public const int HamletMax = 20;
        public const int VillageMin = 20;
        public const int VillageMax = 100;
        public const int TownMin = 200;
        public const int TownMax = 1000;
        public const int CityMin = 3000;

        /// <summary>A village-width site with room for one roadside row only.</summary>
        public static bool IsHamlet(CitySiteType type, float halfWidthMeters) =>
            type == CitySiteType.Village && halfWidthMeters < 130f;

        public static (int Min, int Max) Range(CitySiteType type, float halfWidthMeters)
        {
            if (IsHamlet(type, halfWidthMeters))
                return (HamletMin, HamletMax);
            return type switch
            {
                CitySiteType.Village => (VillageMin, VillageMax),
                CitySiteType.SmallTown => (VillageMin, VillageMax),
                CitySiteType.Town => (TownMin, TownMax),
                _ => (CityMin, int.MaxValue)
            };
        }

        /// <summary>Buildings a settlement of this class grows its suburbs towards.</summary>
        public static int BuildingTarget(CitySiteType type) => type switch
        {
            CitySiteType.SmallTown => 70,
            CitySiteType.Town => 900,
            CitySiteType.City => 3200,
            CitySiteType.Metropolis => 3400,
            _ => 60
        };

        /// <summary>Curved suburb bands around the centre, before the band reaches the site edge.</summary>
        public static int SuburbBands(CitySiteType type) => type switch
        {
            CitySiteType.Town => 6,
            CitySiteType.City => 12,
            CitySiteType.Metropolis => 14,
            _ => 0
        };

        /// <summary>
        ///     Lots the suburb bands plan towards. Hilly sites lose about half of them to the 20%
        ///     footprint rule, so a city plans twice the buildings it wants to keep.
        /// </summary>
        public static int SuburbLotTarget(CitySiteType type) => type switch
        {
            CitySiteType.Town => 900,
            CitySiteType.City => 3000,
            CitySiteType.Metropolis => 3200,
            _ => 0
        };

        public static int CoreBlocks(CitySiteType type) => type switch
        {
            CitySiteType.Village => 10,
            CitySiteType.SmallTown => 26,
            CitySiteType.Town => 55,
            CitySiteType.City => 130,
            CitySiteType.Metropolis => 210,
            _ => 55
        };

        /// <summary>Blocks deep and long for a roadside settlement: no grid, a main street.</summary>
        public static (int Rows, int Columns) VillageGrid(CitySiteType type, bool hamlet)
        {
            if (hamlet)
                return (1, 2);
            return type == CitySiteType.SmallTown ? (2, 6) : (2, 6);
        }

        /// <summary>Lot scale by suburb ring: terraces close in, big estated lots outside.</summary>
        public static float RingLotScale(int ring) =>
            ring < 3 ? 0.45f : ring < 6 ? 0.55f : ring < 8 ? 0.69f : 0.85f;
    }
}
