using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Wraps <see cref="Zombera.World.Roads.CityPrefabRoadNetworkBuilder.GenerateDistrictLots"/>.</summary>
    public sealed class GenerateDistrictLotsStage : WorldBuildStageBase
    {
        public GenerateDistrictLotsStage() : base(WorldBuildStageId.GenerateDistrictLots)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            CityRiverBelt.ActivePlan = context.Artifacts?.Hydrology;
            try
            {
                var routine = CityBuilderStageUtility.RunSync(
                    context,
                    Descriptor.Id,
                    b =>
                    {
                        var field = context.Artifacts?.Landforms;
                        var hydrology = context.Artifacts?.Hydrology;
                        b.LotField = field;
                        b.LotNatural = field;
                        b.LotSeaLevel = context.Artifacts?.RegionalSeaLevel ?? 0f;
                        b.LotWater = hydrology?.FootprintPlan;
                        b.LotWaterMask = WaterMask(hydrology);
                        b.LotTerrace = CityLotFlow.TerraceFromPads(field, context.Artifacts?.CityPads);
                        b.LotRoads = context.Artifacts?.CityGeneratedRoads;
                        b.LotRail = RailSegments(context.Artifacts?.Railway);
                        b.GenerateDistrictLots();
                        LotStateGenerationProjection.ReplaceLots(context, b);
                    });
                while (routine.MoveNext())
                    yield return routine.Current;
            }
            finally
            {
                CityRiverBelt.ActivePlan = null;
            }
        }

        /// <summary>The wet-cell mask the lab build reads from hydrology-depth.f32.</summary>
        private static byte[] WaterMask(HydrologyPlan hydrology)
        {
            if (hydrology?.DepthMeters == null)
                return null;
            var mask = new byte[hydrology.DepthMeters.Length];
            for (var i = 0; i < mask.Length; i++)
                if (hydrology.DepthMeters[i] > 0f)
                    mask[i] = 1;
            return mask;
        }

        private static List<(Vector2 A, Vector2 B)> RailSegments(WorldRailPlan railway)
        {
            var result = new List<(Vector2 A, Vector2 B)>();
            if (railway?.Links == null)
                return result;
            for (var l = 0; l < railway.Links.Count; l++)
            {
                var line = railway.Links[l].Centerline;
                for (var i = 1; line != null && i < line.Count; i++)
                    result.Add((new Vector2(line[i - 1].x, line[i - 1].z),
                        new Vector2(line[i].x, line[i].z)));
            }
            return result;
        }
    }
}
