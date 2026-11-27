using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    [Serializable]
    public sealed class CountrysideSettings
    {
        public float CoarseCellMeters = 30f;
        public float SettledBufferMeters = 40f;
        public float FloodplainReachMeters = 300f;
        public float FloodplainRiseMeters = 4f;
        public float WaterBufferMeters = 30f;
        public float MaxFarmSlopeDeg = 22f;
        public float WoodlotSlopeDeg = 17f;
        public float PastureSlopeDeg = 12f;
        public float BuildSlopeDeg = 10f;
        public float MaxYardRiseMeters = 8f;
        public float FarmSpacingMeters = 450f;
        public float FarmMinTownMeters = 150f;
        public float FarmMaxTownMeters = 6000f;
        public float FarmSetbackMin = 70f;
        public float FarmSetbackMax = 140f;
        public float FarmLaneMaxMeters = 900f;
        public float FarmRoadStepMeters = 30f;
        public float FarmReachMeters = 1000f;
        public float FieldWidthMin = 180f;
        public float FieldWidthMax = 300f;
        public float FieldDepthMin = 140f;
        public float FieldDepthMax = 260f;
        public float MinFieldAreaM2 = 15000f;
        public int SliverFieldMaxCells = 5; // Fields this small are merged into a neighbour.
        public float OrchardChance = 0.25f;
        public float PastureChance = 0.35f;
        public float PaddockMaxTownMeters = 600f; // Paddocks are cut only within this distance of a town.
        public int PaddockMaxCells = 16; // Largest fringe paddock, in coarse cells.
        public int PaddockMinCells = 4; // Smaller fringe regions stay unfarmed.
        public float HouseRoadStepMeters = 25f;
        public float HouseSetbackMeters = 20f;
        public float HouseSpacingMeters = 60f;
        public float HouseFarmClearMeters = 150f;
        public float HouseMaxTownMeters = 2500f;
        public float HouseDensityAtTown = 0.5f;
        public float HouseFalloffMeters = 700f;
        public float HouseWidth = 12f;
        public float HouseDepth = 9f;
    }
}
