using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public interface IWorldWaterRenderer
    {
        IEnumerator BuildSurfaces(HydrologyPlan hydrology, IReadOnlyList<WaterCrossing> crossings, WorldBuildScope scope);

        /// <summary>
        ///     Metrics from the most recent <see cref="BuildSurfaces" />, or default when none has run.
        /// </summary>
        /// <remarks>
        ///     Read THROUGH this interface so the pipeline can record water numbers without referencing the
        ///     renderer's assembly: the City assembly cannot reference Crest, and Crest implements this interface.
        /// </remarks>
        WorldWaterBuildMetrics LastMetrics { get; }

        /// <summary>Clears rebuildable water meshes for <paramref name="scope"/>.</summary>
        void Clear(WorldBuildScope scope);

        /// <summary>
        ///     Full teardown including persistent ocean hosts (hub Reset / session shutdown).
        /// </summary>
        void TearDown();
    }
}
