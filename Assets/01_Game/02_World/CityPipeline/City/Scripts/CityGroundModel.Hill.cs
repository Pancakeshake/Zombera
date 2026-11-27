using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    // CityGroundModel.Hill: footprint choice that also looks at the real hill when a town builds on shaped ground.
    public static partial class CityGroundModel
    {
        // Zone-plan cities and stamped towns choose on their own shaped ground, which is level by design, so the
        // slope check never sees the hill. Ask first for a footprint that is gentle on the hill too; otherwise keep
        // the shaped-ground choice, so no lot goes vacant.
        // R5e (P15): unless that choice stands on a hill steeper than the review's 20% (1,146 houses did). The
        // pad keeps within the lift of the hill under it, since the shaped ground can carry earlier fill above
        // the hill (review padLift).
        private static bool ChooseFootprint(LandformField field, LandformField natural, LandformField hill,
            LandformField ground, HydrologyPlan water, CityGroundLot lot, List<Vector2> footprint, bool[] buildingMask,
            PavingGrid paving, bool stamped, bool streetFirst, out List<Vector2> chosen, out float pad, out float drop)
        {
            if (hill == null || hill == natural)
                return ChooseOnce(field, natural, null, ground, water, lot, footprint, buildingMask, paving, stamped,
                    streetFirst, out chosen, out pad, out drop);
            if (!ChooseOnce(field, natural, hill, ground, water, lot, footprint, buildingMask, paving, stamped,
                    streetFirst, out chosen, out pad, out drop) &&
                (!ChooseOnce(field, natural, null, ground, water, lot, footprint, buildingMask, paving, stamped,
                    streetFirst, out chosen, out pad, out drop) ||
                 FootprintSlopePercent(hill, chosen) > MaxFootSlopePercent))
                return false;
            if (TryMeasure(hill, null, null, chosen, out _, out var hillHigh, out _, true))
                pad = Mathf.Min(pad, hillHigh + 1.4f);
            return true;
        }

        private static bool ChooseOnce(LandformField field, LandformField natural, LandformField hill,
            LandformField ground, HydrologyPlan water, CityGroundLot lot, List<Vector2> footprint, bool[] buildingMask,
            PavingGrid paving, bool stamped, bool streetFirst, out List<Vector2> chosen, out float pad, out float drop)
        {
            return streetFirst
                ? TryChooseStreetFirstFootprint(field, natural, hill, ground, water, lot, footprint, buildingMask,
                    paving, stamped, out chosen, out pad, out drop)
                : TryChooseFootprint(field, natural, hill, ground, water, lot, footprint, buildingMask, paving,
                    out chosen, out pad, out drop);
        }

        // Read from fewer cells than the full footprint (and fewer than a plane needs), a shrunken footprint
        // would pass on "no samples", so it must keep the full footprint's resolution.
        private static bool FitsHill(LandformField hill, List<Vector2> candidate, List<Vector2> baseFootprint)
        {
            if (hill?.WorldHeights == null)
                return true;
            var slope = FootprintSlopeAndCells(hill, candidate, out var cells);
            FootprintSlopeAndCells(hill, baseFootprint, out var baseCells);
            return slope <= MaxFootSlopePercent && (cells >= 3 || cells >= baseCells);
        }

        private static float FootprintSlopePercent(LandformField field, List<Vector2> footprint) =>
            FootprintSlopeAndCells(field, footprint, out _);
    }
}
