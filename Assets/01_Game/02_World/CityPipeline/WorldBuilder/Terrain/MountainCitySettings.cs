using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Code-default tuning for terraced mountain-city pads and their access grade.</summary>
    public static class MountainCitySettings
    {
        /// <summary>Max city access grade (rise/run) the switchback bed and any platform ramp may reach.</summary>
        public const float AccessGradeRatio = 0.10f;

        /// <summary>Width of one terrace platform band, measured along the pad's dominant slope.</summary>
        public const float TierWidthMeters = 90f;

        /// <summary>Largest height change between neighbouring terraces; steeper sites need more bands.</summary>
        public const float MaxTerraceStepMeters = 25f;

        /// <summary>Below this pad slope a city is graded flat instead of terraced.</summary>
        public const float MinTerraceSlope = 0.03f;

        /// <summary>Switchback amplitude as a fraction of the pad's smaller half-extent.</summary>
        public const float SwitchbackAmplitudeFraction = 0.30f;

        /// <summary>
        ///     Dry band kept around every river/lake/ocean cell: a pad or terrace never writes inside a water
        ///     body or its bank band, so the carve's bank freeboard and ribbon edge stay untouched.
        /// </summary>
        public const float BankBandMeters = 45f;
    }
}
