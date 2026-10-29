// Seam for the ambient light lookup: the live GameEnvironment (clock + weather dim) when it has published a
// clock, else the shipped day/night clock through the core LightModel. Point lights are layered on by the host.
using UnityEngine;
using Zombera.Core.Environment;
using Zombera.Environment;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    /// <summary>Ambient light (0..1) at a world position; point lights are layered on by the host.</summary>
    internal interface IPerceptionLightSource
    {
        float Ambient01(Vector3 worldPosition, bool indoors, PerceptionTuning tuning);
    }

    /// <summary>
    ///     Primary source: <see cref="GameEnvironment.AmbientLight01" />, which already includes the clock hour
    ///     and the weather dim. The indoor factor and moonlight floors are applied here, exactly as
    ///     <see cref="LightModel.AmbientAt" /> does. Until a clock owner publishes, the shipped
    ///     <see cref="DayNightController.CurrentHour" /> + <see cref="LightModel" /> path is the fallback.
    /// </summary>
    internal sealed class DayNightPerceptionLightSource : IPerceptionLightSource
    {
        private const float FallbackHour = 12f;

        public float Ambient01(Vector3 worldPosition, bool indoors, PerceptionTuning tuning)
        {
            if (!GameEnvironment.HasClock)
            {
                var clock = DayNightController.Instance;
                var hour = clock != null ? clock.CurrentHour : FallbackHour;
                return LightModel.AmbientAt(hour, indoors, tuning);
            }

            var ambient = GameEnvironment.AmbientLight01;
            return indoors ? IndoorAmbient(ambient, tuning) : ambient;
        }

        /// <summary>Indoor damping with the same moonlight floor as the core hour curve.</summary>
        private static float IndoorAmbient(float ambient, PerceptionTuning tuning)
        {
            var damped = ambient * tuning.IndoorAmbientFactor;
            var floor = tuning.MoonlightFloor * 0.5f;
            if (damped < floor) damped = floor;
            return damped > 1f ? 1f : damped;
        }
    }
}
