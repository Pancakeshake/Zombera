using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // P16 R23 r2: a central housing block on an arterial keeps shop fronts there; its lots facing the arterial are shops.
    internal static partial class CityPrefabResidentialLotBuilder
    {
        private const float ShopFrontMeters = 12f;

        private static List<CityGroundLot> WithShopStrip(CityNamedArea block, List<CityGroundLot> lots)
        {
            if (block.highStreetPoints == null || lots == null)
                return lots;
            foreach (var lot in lots)
                if (FacesHighStreet(lot.Street, block.highStreetPoints))
                    lot.DistrictType = CityDistrictType.Commercial;
            return lots;
        }

        private static bool FacesHighStreet(float[][] street, List<Vector2> points)
        {
            if (street == null || street.Length < 2)
                return false;
            var front = new Vector2((street[0][0] + street[^1][0]) * 0.5f, (street[0][1] + street[^1][1]) * 0.5f);
            foreach (var p in points)
                if ((p - front).sqrMagnitude < ShopFrontMeters * ShopFrontMeters)
                    return true;
            return false;
        }
    }
}
