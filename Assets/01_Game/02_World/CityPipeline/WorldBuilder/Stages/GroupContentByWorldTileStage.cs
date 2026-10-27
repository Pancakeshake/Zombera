using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Records which world tile every built object belongs to, so a tile can later be activated or
    ///     deactivated as a unit. It only indexes existing content - nothing is destroyed or moved.
    ///
    ///     Runs before ValidateAndPublish, which publishes the world the grouping describes.
    /// </summary>
    public sealed class GroupContentByWorldTileStage : WorldBuildStageBase
    {
        public GroupContentByWorldTileStage() : base(WorldBuildStageId.GroupContentByWorldTile) { }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();

            if (context.CityBuilder == null)
            {
                context.Progress?.Report(Descriptor.Id, 1f, "Skipped (no city builder)");
                yield break;
            }

            context.Progress?.Report(Descriptor.Id, 0.1f, "Grouping content by world tile");

            // One frame before the bucket pass so the progress report is not overwritten by the final one in
            // the same editor tick.
            yield return null;

            var report = WorldTileContentGrouping.Build(context.CityBuilder.transform, out _);
            report += NavReadyReport(context);

            if (context.Options?.DeactivateOutsideSpawnRegion == true)
            {
                var activation = SpawnRegionTileActivation.DeactivateOutsideKeep(
                    context.CityBuilder.transform, context, context.Options.SpawnRegionRadiusMeters);
                report = report + " | spawnRegion: " + activation;
            }

            context.Progress?.Report(Descriptor.Id, 1f, report);
        }

        /// <summary>
        ///     Summarizes NavMesh-readiness coverage immediately before any spawn-region deactivation, so a
        ///     tile whose NavMesh never reached the cache is visible in the stage report.
        /// </summary>
        private static string NavReadyReport(WorldBuildContext context)
        {
            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog == null) return " navReady=unknown";

            var ready = new List<WorldTileInfo>(catalog.Count);
            catalog.CopyTilesAtOrAbove(WorldTileState.NavigationReady, ready);

            var count = ready.Count;
            var total = catalog.Count;
            if (count < total)
            {
                Debug.LogWarning(
                    $"[GroupContentByWorldTile] only {count}/{total} tiles NavigationReady before " +
                    "spawn-region deactivation - their NavMesh may be missing from the cache");
            }

            return $" navReady={count}/{total}";
        }
    }
}
