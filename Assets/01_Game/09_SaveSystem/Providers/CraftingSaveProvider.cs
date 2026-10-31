using UnityEngine;
using Zombera.Core;
using Zombera.Inventory.Crafting;

namespace Zombera.Systems
{
    /// <summary>
    ///     Persists the bill world (bills + held inputs + recipe book) in place of the retired queue.
    ///     Priority 50 runs after the job board restore at 95 and before the owner reconcile, which is
    ///     what lets <c>Rebind</c> clear AwaitingOwner before anything can cancel it.
    /// </summary>
    public class CraftingSaveProvider : MonoBehaviour, ISaveProvider
    {
        public int Priority => 50;

        public void OnSave(GameSaveData saveData)
        {
            var service = CraftingService.Instance;
            if (service == null || saveData == null)
            {
                return;
            }

            var crafting = saveData.crafting;
            if (crafting == null)
            {
                crafting = new CraftingSaveData();
                saveData.crafting = crafting;
            }

            crafting.version = CraftingSaveData.CurrentVersion;
            crafting.world = service.CaptureWorld();
            crafting.queueEntries.Clear();
        }

        public void OnLoad(GameSaveData saveData)
        {
            var service = CraftingService.Instance;
            if (service == null || saveData == null || saveData.crafting == null)
            {
                return;
            }

            var crafting = saveData.crafting;
            if (crafting.version < CraftingSaveData.CurrentVersion)
            {
                service.ImportLegacyQueue(crafting.queueEntries);
                return;
            }

            service.RestoreWorld(crafting.world);
        }
    }
}
