using UnityEngine;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Outbreak stage for a world point, from Population's per-city snapshot with the day-gated
    /// <see cref="OutbreakGate" /> as the fallback. Mapping (documented contract):
    ///
    /// <code>
    /// city snapshot known (PopulationService bootstrapped, city ordinal found, Total > 0):
    ///   Alive + Sheltering == 0            -> Collapse   (nobody left living as a civilian)
    ///   Alive + Sheltering &lt; Total        -> Outbreak   (the city has begun losing people)
    ///   all alive/sheltering               -> fall through to the phase table
    /// OutbreakGate.CurrentPhase (no city snapshot, or the city still looks untouched):
    ///   Dormant, Incipient                 -> PreOutbreak (households not yet picked over)
    ///   Escalating                         -> Outbreak
    ///   Saturated                          -> Collapse
    /// </code>
    /// </summary>
    public sealed class PopulationOutbreakStageSource : IOutbreakStageSource
    {
        public OutbreakStage GetStage(WorldPoint p)
        {
            return TryGetCityStage(p, out var stage)
                ? stage
                : MapPhase(OutbreakGate.CurrentPhase);
        }

        public static OutbreakStage MapPhase(OutbreakPhase phase)
        {
            switch (phase)
            {
                case OutbreakPhase.Escalating:
                    return OutbreakStage.Outbreak;
                case OutbreakPhase.Saturated:
                    return OutbreakStage.Collapse;
                default:
                    return OutbreakStage.PreOutbreak;
            }
        }

        /// <summary>City counts override the phase only once civilians start disappearing.</summary>
        public static bool TryMapCityCounts(
            int total,
            int alive,
            int sheltering,
            out OutbreakStage stage)
        {
            stage = OutbreakStage.PreOutbreak;
            if (total <= 0)
            {
                return false;
            }

            var civilians = alive + sheltering;
            if (civilians <= 0)
            {
                stage = OutbreakStage.Collapse;
                return true;
            }

            if (civilians < total)
            {
                stage = OutbreakStage.Outbreak;
                return true;
            }

            return false;
        }

        private static bool TryGetCityStage(WorldPoint p, out OutbreakStage stage)
        {
            stage = OutbreakStage.PreOutbreak;
            var service = PopulationService.Instance;
            if (service == null || !service.IsBootstrapped)
            {
                return false;
            }

            if (!service.TryGetCityOrdinalAt(new Vector2(p.X, p.Z), out var cityOrdinal))
            {
                return false;
            }

            if (!service.TryGetCityOutbreak(cityOrdinal, out var view))
            {
                return false;
            }

            return TryMapCityCounts(view.Total, view.Alive, view.Sheltering, out stage);
        }
    }
}
