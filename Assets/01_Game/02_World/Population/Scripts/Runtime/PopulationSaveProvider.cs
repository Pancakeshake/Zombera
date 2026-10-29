using UnityEngine;
using Zombera.Core;
using Zombera.World.Population;

namespace Zombera.Systems
{
    /// <summary>
    ///     Save seam for the population layer: one payload string holding the seed, the world clock and one
    ///     delta document per city. Registration is the same one-line auto-add the other providers use in
    ///     <see cref="SaveManager.EnsureDefaultProvidersPresent" />.
    /// </summary>
    public sealed class PopulationSaveProvider : MonoBehaviour, ISaveProvider
    {
        /// <summary>After world state, before UI/gameplay providers that might need the records.</summary>
        public int Priority => 500;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;
            var service = PopulationService.Instance;
            saveData.populationState = service != null ? service.CaptureSavePayload() : string.Empty;
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null || string.IsNullOrEmpty(saveData.populationState)) return;
            PopulationService.StashPendingRestore(saveData.populationState);
        }
    }
}
