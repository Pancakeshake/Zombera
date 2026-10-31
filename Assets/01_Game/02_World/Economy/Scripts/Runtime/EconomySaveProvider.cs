// Save seam for the economy ledger. The provider lives beside PopulationSaveProvider and registers the same way.
using UnityEngine;
using Zombera.Core;
using Zombera.Economy.Host;

namespace Zombera.Systems
{
    public sealed class EconomySaveProvider : MonoBehaviour, ISaveProvider
    {
        /// <summary>After world state, next to the population payload.</summary>
        public int Priority => 520;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;
            var service = EconomyService.Instance;
            service?.CloseSession();
            saveData.economyState = service != null ? service.CaptureState() : string.Empty;
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;
            EconomyService.Instance?.CloseSession();
            EconomyService.StashPendingRestore(saveData.economyState ?? string.Empty);
        }
    }
}
