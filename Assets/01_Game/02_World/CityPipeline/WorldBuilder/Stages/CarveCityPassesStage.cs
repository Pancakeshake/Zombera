using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Brief 33 W1 — carve a city-to-city pass between every pair of city-linked pads.
    ///     <para>
    ///     PLACED after <c>ReserveCityPads</c> (the corridor is pinned on the pads' highway anchors) and
    ///     before <c>ErodeLandforms</c> (the carved walls are then shaped by the same thermal process as
    ///     natural terrain). Registered in <c>WorldBuildStageRegistry</c> with explicit prerequisites.
    ///     </para>
    /// </summary>
    public sealed class CarveCityPassesStage : WorldBuildStageBase
    {
        public CarveCityPassesStage() : base(WorldBuildStageId.CarveCityPasses)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformField is required.");
            if (context.Profile?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformProfile is required.");
            if (context.Artifacts.Sites == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldSitePlan is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Carving city passes");

            var profile = context.Profile;
            if (!profile.Landforms.EnableCityPasses)
            {
                MountainPassFlankSmoothing.ProtectCarvedFloors(context.Artifacts.Landforms, null);
                Debug.Log("[CarveCityPasses] disabled by profile");
                context.Progress?.Report(Descriptor.Id, 1f, "City passes disabled");
                yield break;
            }

            var seaLevel = profile.Hydrology != null ? profile.Hydrology.SeaLevelWorldY : 0f;
            var report = CityPassCarver.Carve(
                context.Artifacts.Landforms,
                context.Artifacts.CityPads,
                context.Artifacts.Sites.CitySites,
                profile.Landforms,
                profile.RoadNetworkSettings,
                context.Session.Seed,
                context.WorldBuilder?.TerrainQuery,
                context.Artifacts.Orogen,
                seaLevel);

            MountainPassFlankSmoothing.ProtectCarvedFloors(context.Artifacts.Landforms, report);
            var carved = report != null ? report.CarvedCells : 0;
            if (report != null)
            {
                Debug.Log(
                    "[CarveCityPasses] links=" + report.LinkCount +
                    " corridors=" + report.CorridorCount +
                    " carvedCells=" + report.CarvedCells +
                    " maxCut=" + report.MaxCutMeters.ToString("F1") + "m" +
                    " maxFloorGrade=" + report.MaxFloorGradeDegrees.ToString("F2") + "deg" +
                    " removed=" + report.RemovedVolumeCubicMeters.ToString("F0") + "m3" +
                    " detour=" + (report.StraightLengthMeters > 0.01f
                        ? (report.TotalLengthMeters / report.StraightLengthMeters).ToString("F3")
                        : "n/a"));
            }

            context.Artifacts.SetLandforms(context.Artifacts.Landforms);
            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            context.Progress?.Report(Descriptor.Id, 1f, $"Carved {carved} cell(s) into city passes");
            yield break;
        }
    }
}
