using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Per-stage time budget: max(floor, baseline x factor). A stage with no baseline entry is unbudgeted.
    ///     The runner fails a stage that is still yielding past its budget (WorldBuildStageBudgetGate).
    /// </summary>
    [Serializable]
    public sealed class WorldBuildStageBudgetSettings
    {
        [Serializable]
        public struct Baseline
        {
            public string stage;
            public float seconds;

            public Baseline(string stage, float seconds)
            {
                this.stage = stage;
                this.seconds = seconds;
            }
        }

        [SerializeField] private bool enabled = true;
        [SerializeField, Min(1f)] private float factor = 10f;
        [SerializeField, Min(0f)] private float floorSeconds = 30f;

        [Tooltip("Seconds per stage: hub perf report of the last good full run (2026-11-04), raised to the seed-1 " +
                 "times P3 measured for Stamp (7.8 s, 09-24), Paint (48), Tunnels (34) and Carve (30).")]
        [SerializeField] private List<Baseline> baselines = DefaultBaselines();

        public WorldBuildStageBudgetSettings()
        {
        }

        public WorldBuildStageBudgetSettings(float factor, float floorSeconds, params Baseline[] baselines)
        {
            this.factor = factor;
            this.floorSeconds = floorSeconds;
            this.baselines = new List<Baseline>(baselines);
        }

        /// <returns>The stage's budget in seconds, or 0 when budgets are off or the stage has no baseline.</returns>
        public float BudgetSeconds(WorldBuildStageId stage, out float baselineSeconds)
        {
            baselineSeconds = 0f;
            if (!enabled || baselines == null)
                return 0f;

            var name = stage.ToString();
            for (var i = 0; i < baselines.Count; i++)
            {
                if (baselines[i].stage != name)
                    continue;
                baselineSeconds = baselines[i].seconds;
                return Math.Max(floorSeconds, baselineSeconds * factor);
            }

            return 0f;
        }

        private static List<Baseline> DefaultBaselines() => new()
        {
            new("ResetGeneratedWorld", 8.6f),
            new("EnsureWorldBuilderStack", 0f),
            new("ValidateWorldProfile", 0f),
            new("CreateGlobalWorldPlan", 0f),
            new("AllocateTerrainGrid", 1f),
            new("GenerateBaseLandforms", 0.8f),
            new("ReserveCityPads", 1.3f),
            new("CarveCityPasses", 1.5f),
            new("ErodeLandforms", 1.7f),
            new("SolveHydrology", 1.6f),
            new("CarveWaterFeatures", 30f),
            new("ClassifyBiomesAndBuildability", 2.1f),
            new("ConfigureSkyAndWeather", 0.1f),
            new("InitializeEnvironmentState", 0.2f),
            new("BindWeatherConsumers", 0f),
            new("BuildOceanSurfaces", 0.1f),
            new("BuildWaterSurfaces", 0f),
            new("SelectCitySitesAndLandmarks", 1.9f),
            new("PlanInterCityHighways", 2f),
            new("ApplyCityPads", 1.7f),
            new("GenerateNamedAreas", 0.1f),
            new("GenerateDistrictLots", 0.5f),
            new("PaintNaturalSurfaces", 48f),
            new("PlanRoadsAndHighways", 0.1f),
            new("RefineRoadsAgainstTerrain", 2.1f),
            new("ResolveWaterCrossings", 0f),
            new("ResolveMountainTunnels", 34f),
            new("StampInfrastructureTerrain", 7.8f),
            new("BuildEasyRoadsMeshes", 30.7f),
            new("SyncInfrastructureSurfaces", 0f),
            new("PlaceWildernessPois", 0f),
            new("PlaceWildernessNature", 4.5f),
            new("EnsureHouseInteriorChunks", 3.6f),
            new("EnsureBuildingProxies", 13.6f),
            new("PlaceBuildings", 3.2f),
            new("GenerateLotTerrain", 8.7f),
            new("BuildStreetPlacementGrid", 1.1f),
            new("GenerateFences", 12.3f),
            new("BuildParks", 0.4f),
            new("PlaceCityTrees", 1.5f),
            new("GenerateRoadMarkings", 0f),
            new("GenerateTrafficLights", 0.2f),
            new("GenerateStreetSigns", 0.6f),
            new("GenerateStreetLamps", 0.3f),
            new("GeneratePowerLines", 1.3f),
            new("GenerateStreetFurniture", 0.4f),
            new("GenerateParkedCars", 1.2f),
            new("FinalizeTerrainTiles", 0.3f),
            new("QueueNavMesh", 467f),
            new("GroupContentByWorldTile", 0.7f),
            new("ValidateAndPublish", 0.9f),
        };
    }
}
