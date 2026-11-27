// CityGroundModel.CentredRetry: a front-anchored footprint that finds no ground retries the pre-R32 centred one.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public partial class CityGroundLot
    {
        // R32 (P15): set only while the centred footprint is retried
        internal bool Centred;
    }

    public static partial class CityGroundModel
    {
        internal static int CentredRetries;

        private static bool ChooseOrCentre(LandformField field, LandformField natural, LandformField hill,
            LandformField ground, HydrologyPlan water, CityGroundLot lot, ref List<Vector2> footprint,
            bool[] buildingMask, PavingGrid paving, bool stamped, bool streetFirst, out List<Vector2> chosen,
            out float pad, out float drop)
        {
            if (ChooseFootprint(field, natural, hill, ground, water, lot, footprint, buildingMask, paving, stamped,
                    streetFirst, out chosen, out pad, out drop))
                return true;
            if (!streetFirst && !IsHouseFront(lot))
                return false;
            lot.Centred = true;
            var centred = BuildingFootprint(lot);
            var found = ChooseFootprint(field, natural, hill, ground, water, lot, centred, buildingMask, paving,
                stamped, streetFirst, out chosen, out pad, out drop);
            lot.Centred = false;
            if (!found)
                return false;
            footprint = centred;
            CentredRetries++;
            return true;
        }
    }
}
