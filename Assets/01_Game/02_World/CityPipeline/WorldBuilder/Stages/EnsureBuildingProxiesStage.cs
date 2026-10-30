using System;
using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Rebuilds only stale building proxies before buildings are placed. The editor binder installs
    ///     <see cref="HouseChunkPipelineHook.EnsureProxies"/>; without it (a player build) the stage is a no-op.
    /// </summary>
    public sealed class EnsureBuildingProxiesStage : WorldBuildStageBase
    {
        public EnsureBuildingProxiesStage() : base(WorldBuildStageId.EnsureBuildingProxies)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (Application.isPlaying)
            {
                context.Progress?.Report(Descriptor.Id, 1f, "skipped: play mode");
                yield break;
            }

            var ensure = HouseChunkPipelineHook.EnsureProxies;
            if (ensure == null)
            {
                context.Progress?.Report(Descriptor.Id, 1f, "skipped: no editor hook");
                yield break;
            }

            context.Progress?.Report(Descriptor.Id, 0.1f, "Ensuring");
            var line = ensure();
            Debug.Log("[WorldBuild] EnsureBuildingProxies: " + line);
            if (HouseChunkPipelineHook.IsFailure(line))
                throw new InvalidOperationException(line);

            context.Progress?.Report(Descriptor.Id, 1f, "Complete");
            yield break;
        }
    }
}
