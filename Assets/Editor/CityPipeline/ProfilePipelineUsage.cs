#if UNITY_EDITOR
// ProfilePipelineUsage.cs
// Which pipeline stages read each terrain profile, so a profile can say what it affects.
//
// DERIVED, NOT DECLARED. These lists come from searching the stage sources for `context.Profile.<X>`, plus the
// binder call sites that hand the whole profile to a helper (BindOceanProfile / BindWaterProfile read
// profile.Water and profile.Hydrology, which a plain field search does not see). There is no declarative registry
// mapping a profile to its consumers, so this is a SNAPSHOT rather than a computed fact: a stage that starts
// reading a profile will not appear here until this table is updated by hand.
//
// Stage IDs are stored, never the displayed NUMBERS. The number is a stage's position in the registry, so it
// shifts if stage order changes; an id survives that and the number is recomputed on display.

using System;
using System.Collections.Generic;
using System.Text;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Profile to consuming-stages lookup for the profile inspectors.</summary>
    internal static class ProfilePipelineUsage
    {
        private static readonly Dictionary<Type, WorldBuildStageId[]> ByProfile = new()
        {
            [typeof(TerrainGridProfile)] = new[]
            {
                WorldBuildStageId.AllocateTerrainGrid,
                WorldBuildStageId.GenerateBaseLandforms,
                WorldBuildStageId.CarveWaterFeatures,
                WorldBuildStageId.PlanInterCityHighways,
                WorldBuildStageId.ApplyCityPads,
                WorldBuildStageId.ValidateAndPublish
            },
            [typeof(HydrologyProfile)] = new[]
            {
                WorldBuildStageId.AllocateTerrainGrid,
                WorldBuildStageId.GenerateBaseLandforms,
                WorldBuildStageId.ReserveCityPads,
                WorldBuildStageId.ErodeLandforms,
                WorldBuildStageId.SolveHydrology,
                WorldBuildStageId.CarveWaterFeatures,
                WorldBuildStageId.ClassifyBiomesAndBuildability,
                WorldBuildStageId.BuildOceanSurfaces,
                WorldBuildStageId.BuildWaterSurfaces,
                WorldBuildStageId.PlanInterCityHighways,
                WorldBuildStageId.ApplyCityPads,
                WorldBuildStageId.RefineRoadsAgainstTerrain,
                WorldBuildStageId.ResolveWaterCrossings,
                WorldBuildStageId.ResolveMountainTunnels,
                WorldBuildStageId.FinalizeTerrainTiles,
                WorldBuildStageId.ValidateAndPublish
            },
            [typeof(LandformProfile)] = new[]
            {
                WorldBuildStageId.GenerateBaseLandforms,
                WorldBuildStageId.ReserveCityPads,
                WorldBuildStageId.ErodeLandforms,
                WorldBuildStageId.SolveHydrology,
                WorldBuildStageId.CarveWaterFeatures,
                WorldBuildStageId.ClassifyBiomesAndBuildability,
                WorldBuildStageId.BuildOceanSurfaces,
                WorldBuildStageId.ApplyCityPads,
                WorldBuildStageId.PaintNaturalSurfaces,
                WorldBuildStageId.RefineRoadsAgainstTerrain
            },
            [typeof(WorldWaterProfile)] = new[]
            {
                WorldBuildStageId.CarveWaterFeatures,
                WorldBuildStageId.BuildOceanSurfaces,
                WorldBuildStageId.BuildWaterSurfaces,
                WorldBuildStageId.StampInfrastructureTerrain,
                WorldBuildStageId.BuildEasyRoadsMeshes
            },
            [typeof(WorldEnvironmentProfile)] = new[]
            {
                WorldBuildStageId.ConfigureSkyAndWeather,
                WorldBuildStageId.InitializeEnvironmentState
            },
            [typeof(WorldNatureProfile)] = new[]
            {
                WorldBuildStageId.PlaceWildernessNature
            },
            [typeof(WorldPoiProfile)] = new[]
            {
                WorldBuildStageId.PlaceWildernessPois
            }
        };

        /// <summary>
        ///     A one-line description of the stages that read <paramref name="profileType"/>, or null when the
        ///     profile has no entry - in which case the inspector shows nothing rather than an empty claim.
        /// </summary>
        public static string Describe(Type profileType)
        {
            if (profileType == null || !ByProfile.TryGetValue(profileType, out var stages) || stages.Length == 0)
                return null;

            var builder = new StringBuilder();
            builder.Append("Read by ").Append(stages.Length).Append(stages.Length == 1 ? " stage: " : " stages: ");
            for (var i = 0; i < stages.Length; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(WorldBuildStageReplay.StageNumber(stages[i])).Append(". ").Append(stages[i]);
            }

            return builder.ToString();
        }

        /// <summary>Stages that read <paramref name="profileType"/>, or an empty array when none are recorded.</summary>
        public static IReadOnlyList<WorldBuildStageId> StagesFor(Type profileType) =>
            profileType != null && ByProfile.TryGetValue(profileType, out var stages)
                ? stages
                : Array.Empty<WorldBuildStageId>();
    }
}
#endif
