using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    /// Yield until scoped ContentReady tiles reach NavigationReady (or timeout).
    /// NavMesh service bakes asynchronously after ContentReady; this stage waits and reports.
    /// </summary>
    public sealed class QueueNavMeshStage : WorldBuildStageBase
    {
        private const float TimeoutSeconds = 120f;

        public QueueNavMeshStage() : base(WorldBuildStageId.QueueNavMesh)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.WorldBuilder?.TileCatalog == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldTileCatalog is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Waiting for NavMesh readiness");

            var catalog = context.WorldBuilder.TileCatalog;
            var required = new List<WorldTileCoord>(32);
            CollectRequired(catalog, context.Scope.BoundsXZ, required);

            if (required.Count == 0)
            {
                context.Progress?.Report(Descriptor.Id, 1f, "No tiles require NavMesh");
                yield break;
            }

            var start = Time.realtimeSinceStartup;

            // THE PIPELINE CREATES THE NAVMESH. A pure wait could never complete in the world-gen scene:
            // the only writer of NavigationReady is StreamingNavMeshTileService (via
            // WorldBuilderService.ReportNavigationResult), that component was not present there, so 0/144
            // was permanent - the stage burned its whole budget and threw. Bake synchronously first, then
            // verify, and keep the wait loop below only as the path for a runtime session where an async
            // service legitimately bakes over frames.
            var bakeNote = TryBakeSynchronously(context);
            if (!string.IsNullOrEmpty(bakeNote))
            {
                context.Progress?.Report(Descriptor.Id, 0.5f, bakeNote);
                Debug.Log("[QueueNavMesh] " + bakeNote);
            }

            while (true)
            {
                context.Cancellation.ThrowIfRequested();
                var ready = CountAtOrAbove(catalog, required, WorldTileState.NavigationReady);
                var progress = Mathf.Clamp01(ready / (float)required.Count);
                context.Progress?.Report(Descriptor.Id, progress, $"NavMesh {ready}/{required.Count}");

                if (ready >= required.Count)
                    break;

                if (Time.realtimeSinceStartup - start > TimeoutSeconds)
                {
                    throw new WorldBuildStageException(
                        Descriptor.Id,
                        $"NavMesh timeout: {ready}/{required.Count} tiles NavigationReady.");
                }

                yield return null;
            }

            context.Progress?.Report(Descriptor.Id, 1f, "NavMesh ready");
        }

        private static void CollectRequired(
            WorldTileCatalog catalog,
            Rect boundsXZ,
            List<WorldTileCoord> required)
        {
            var buffer = new List<WorldTileInfo>(64);
            catalog.CopyTilesIntersecting(boundsXZ, buffer);
            for (var i = 0; i < buffer.Count; i++)
            {
                if (buffer[i].State >= WorldTileState.ContentReady)
                    required.Add(buffer[i].Coord);
            }
        }

        private static int CountAtOrAbove(
            WorldTileCatalog catalog,
            List<WorldTileCoord> coords,
            WorldTileState minimum)
        {
            var count = 0;
            for (var i = 0; i < coords.Count; i++)
            {
                if (!catalog.TryGetTile(coords[i], out var info)) continue;
                if (info.State >= minimum)
                    count++;
            }

            return count;
        }

        /// <summary>
        ///     Asks the cross-assembly hook to bake the scoped tiles synchronously and returns its report, or
        ///     explains that nothing is registered to bake with.
        /// </summary>
        /// <remarks>
        ///     THE HOOK IS NULL AT RUNTIME BY DESIGN. It is registered editor-only, because in the editor
        ///     nothing else will ever promote a tile to NavigationReady while at runtime the streaming service
        ///     bakes each tile as it streams in - and a synchronous bake here would double-build the same
        ///     NavMesh. A null hook therefore means "runtime path: wait, do not bake".
        ///     <para>
        ///     It also cannot be a direct call: this stage is in Zombera.World.City, and Zombera.World
        ///     references it, so the reverse reference would be an assembly cycle.
        ///     </para>
        /// </remarks>
        private static string TryBakeSynchronously(WorldBuildContext context)
        {
            var bake = Zombera.Systems.TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds;
            if (bake == null)
                return null;

            // The water line is what lets the bake skip tiles with no walkable surface: deep water is
            // swim-only, so a fully submerged tile needs no NavMesh and building one costs ~2 s to produce
            // nothing. NaN would mean "bake everything".
            var seaLevel = context?.Profile?.Hydrology != null
                ? context.Profile.Hydrology.SeaLevelWorldY
                : float.NaN;

            return "synchronous bake: " + bake(context.Scope.BoundsXZ, seaLevel);
        }
    }
}
