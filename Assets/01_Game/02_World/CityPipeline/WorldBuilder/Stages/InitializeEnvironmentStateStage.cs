using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Seeds or restores deterministic weather state for the session.</summary>
    public sealed class InitializeEnvironmentStateStage : WorldBuildStageBase
    {
        public InitializeEnvironmentStateStage() : base(WorldBuildStageId.InitializeEnvironmentState)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.2f, "Initializing environment state");

            var profile = context.Profile?.Environment;
            if (profile == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldEnvironmentProfile is required.");

            var weatherSeed = WorldSubsystemSeeds.Derive(
                context.Session.Seed, context.Session.ProfileVersion, WorldSubsystemSeeds.Weather);
            var rng = new DeterministicRng(weatherSeed);

            var weather = context.WorldBuilder?.WeatherSource as WorldWeatherDirector;
            var envContext = new WorldEnvironmentContext
            {
                Session = context.Session,
                Profile = profile,
                Rng = rng
            };

            if (weather != null)
                weather.Configure(envContext);
            else
                Debug.LogWarning(
                    "[InitializeEnvironmentStateStage] WorldWeatherDirector not bound.",
                    context.WorldBuilder);

            // THE ENVIRONMENT BACKEND IS NOT CONFIGURED HERE, and it must not be. ConfigureSkyAndWeatherStage runs
            // immediately before this stage in registry order and already calls backend.Configure with the same
            // WorldEnvironmentContext, so this was a duplicate of work that had just completed.
            //
            // Measured on the seed-1 Large play-area build: the second call WEDGED THE MAIN THREAD. 11 stages had
            // succeeded in ~14 s (CarveWaterFeatures 5.35 s, ClassifyBiomes 2.03 s, ConfigureSkyAndWeather 0.17 s),
            // then InitializeEnvironmentState reported Running with duration 0 while Time.frameCount stayed at 3 for
            // 360 s - the editor had to be restarted. Because the runner executes a stage body inline up to its first
            // yield, a stage that never returns stops EVERY later stage: no tile ever reached ContentReady.
            //
            // Re-adding this call means re-adding that hang. The backend's Configure is not idempotent, and
            // ConfigureSkyAndWeatherStage is the owner of "apply the environment profile".
            context.WorldBuilder?.OceanWaterRenderer?.RebindPrimaryLight();

            yield return null;
            context.Progress?.Report(Descriptor.Id, 1f, "Environment state ready");
        }
    }
}
