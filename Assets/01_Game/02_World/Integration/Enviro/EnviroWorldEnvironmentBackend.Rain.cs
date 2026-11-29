// Rain readback partial: publishes the rain Enviro 3 is drawing as GameEnvironment.Rain01.
using System.Collections;
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.World.Enviro
{
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        // Enviro 3's effects preset names its rain particle type "Rain"; emissionRate is its live 0..1 level.
        private const string RainEffectName = "Rain";

        /// <summary>
        /// Runs on the fog tick of the owning backend. Enviro fades the rain emission over a weather
        /// transition, so water ripples and road wetness follow the drawn rain instead of jumping to the
        /// weather target. With no Enviro manager or no rain effect, the weather owner's value stays.
        /// </summary>
        private void TickRainReadback()
        {
            if (!TryGetEnviroManager(out var manager) || manager == null) return;
            if (!TryReadRainEmission(manager, out var rain01)) return;
            GameEnvironment.PublishRain(rain01);
        }

        private static bool TryReadRainEmission(object manager, out float rain01)
        {
            rain01 = 0f;
            var settings = GetMemberValue(GetMemberValue(manager, "Effects"), "Settings");
            if (!(GetMemberValue(settings, "effectTypes") is IList types)) return false;

            var found = false;
            for (var i = 0; i < types.Count; i++)
            {
                var type = types[i];
                if (!RainEffectName.Equals(GetMemberValue(type, "name") as string)) continue;
                if (!(GetMemberValue(type, "emissionRate") is float rate)) continue;
                rain01 = Mathf.Max(rain01, rate);
                found = true;
            }

            return found;
        }
    }
}
