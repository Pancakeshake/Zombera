// WantedSaveProvider: the ISaveProvider for the wanted payload. It lives with the host in Zombera.World
// because the payload type is Gameplay's (GameSaveData) and Zombera.World references both Save and Gameplay,
// so no separate shared file is needed. The payload and the stable-key rules stay in Gameplay/Core; this
// class only captures and forwards.
using UnityEngine;
using Zombera.Core;
using Zombera.Wanted.Host;

namespace Zombera.Systems
{
    public sealed class WantedSaveProvider : MonoBehaviour, ISaveProvider
    {
        public int Priority => 80;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            saveData.wanted ??= new WantedSaveData();
            WantedService service = WantedService.Instance;
            if (service == null)
            {
                saveData.wanted.hasData = false;
                return;
            }

            service.WriteSave(saveData.wanted);
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData?.wanted is not { hasData: true }) return;
            WantedService.ApplyOrQueueLoad(saveData.wanted);
        }
    }
}
