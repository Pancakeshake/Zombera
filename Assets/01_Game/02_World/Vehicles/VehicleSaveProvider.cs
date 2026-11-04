// VehicleSaveProvider: the ISaveProvider for the saved-car payload. It captures from the vehicle host and
// forwards one apply-or-queue call on load, following the WantedSaveProvider pattern.
using UnityEngine;
using Zombera.Core;
using Zombera.World.Vehicles;

namespace Zombera.Systems
{
    public sealed class VehicleSaveProvider : MonoBehaviour, ISaveProvider
    {
        public int Priority => 40;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            saveData.vehicles ??= new VehicleSaveData();
            VehicleDrivingService service = VehicleDrivingService.Instance;
            if (service == null)
            {
                saveData.vehicles.hasData = false;
                return;
            }

            saveData.vehicles = service.BuildSaveData();
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData?.vehicles is not { hasData: true }) return;
            VehicleDrivingService.ApplyOrQueueLoad(saveData.vehicles);
        }
    }
}
