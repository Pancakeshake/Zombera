using System;
using UnityEngine;

namespace Zombera.World.City
{
    [Serializable]
    public struct CityNamedAreaBuildingLayoutSettings
    {
        public float gridCellMeters;
        public float streetSetbackMeters;
        public float polygonSafetyMarginMeters;
        public float minBuildingSpacingMeters;
        public float footprintPaddingMeters;
        public int rowsPerRoadSide;
        public float rowSpacingMeters;
        public bool fillInterior;
        public bool placePerimeterRows;

        /// <summary>
        ///     How many of the LARGEST buildings that fit a span are eligible for the random pick. 0 means
        ///     EVERY candidate that fits.
        ///
        ///     This was a hardcoded 3, and the candidates are sorted widest-first before the pick, so the
        ///     choice was always between the three biggest buildings that fit. On the residential set - 30
        ///     prefabs across 12 sizes from 3x4 to 6x5 - that collapses most lots onto the same handful of
        ///     large sizes, which is why placed houses looked repetitive and skewed big. Setting 0 uses the
        ///     full range the lot can actually hold.
        ///
        ///     A non-zero value is still meaningful: it deliberately keeps the large end, which fills a lot
        ///     more completely and leaves fewer gaps, at the cost of size variety.
        /// </summary>
        public int sizeChoiceCount;

        public static CityNamedAreaBuildingLayoutSettings CreateDefault()
        {
            return new CityNamedAreaBuildingLayoutSettings
            {
                gridCellMeters = 3f,
                streetSetbackMeters = 7f,
                polygonSafetyMarginMeters = 2f,
                minBuildingSpacingMeters = 1.5f,
                footprintPaddingMeters = 1.5f,
                rowsPerRoadSide = 1,
                rowSpacingMeters = 3f,
                fillInterior = true,
                placePerimeterRows = true,
                sizeChoiceCount = 0
            };
        }

        public void Clamp()
        {
            gridCellMeters = Mathf.Max(1f, gridCellMeters);
            streetSetbackMeters = Mathf.Max(0f, streetSetbackMeters);
            polygonSafetyMarginMeters = Mathf.Max(0f, polygonSafetyMarginMeters);
            minBuildingSpacingMeters = Mathf.Max(0f, minBuildingSpacingMeters);
            footprintPaddingMeters = Mathf.Max(0f, footprintPaddingMeters);
            rowsPerRoadSide = Mathf.Max(0, rowsPerRoadSide);
            rowSpacingMeters = Mathf.Max(0f, rowSpacingMeters);
            sizeChoiceCount = Mathf.Max(0, sizeChoiceCount);
        }
    }
}
