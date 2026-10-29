using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>
    ///     STAGED adapter (tools/offline/population-apply/Runtime → A:\Zombera). It is the only place that binds the
    ///     house layer into the host, and it is absent from the worktree's Assets/ on purpose: the worktree has no
    ///     Zombera.Interiors / Zombera.World.City.Interiors, so Runtime/ exposes
    ///     <see cref="PopulationHouseSourceFactory" /> and this file fills it in when the live project starts.
    ///     BeforeSceneLoad runs before <see cref="PopulationService" />'s AfterSceneLoad install, so the factory is
    ///     always in place before the first Playing frame polls it.
    /// </summary>
    public static class PopulationHouseSourceRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            PopulationHouseSourceFactory.HouseSourceFactory = () => new HouseRegistryPopulationSource();
        }
    }
}
