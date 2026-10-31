// Save half of the house-wall breach feature: stores the breach set by stable house key so a wall blown out
// survives a reload and a streamed-out/streamed-in proxy. The host owns the data; this provider only moves it
// through GameSaveData, exactly like PlayerStructureSaveProvider moves its tile store.

using UnityEngine;
using Zombera.Core;
using Zombera.World.Building.Navigation;

namespace Zombera.Systems
{
    /// <summary>Persists <see cref="HouseWallBreachHost" />'s breach set into <c>GameSaveData.houseWallBreaches</c>.</summary>
    [DisallowMultipleComponent]
    public sealed class HouseWallBreachSaveProvider : MonoBehaviour, ISaveProvider
    {
        private static bool _loggedMissingHost;

        /// <summary>After player structures (30); the breach set has no ordering dependency on them.</summary>
        public int Priority => 35;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            var host = HouseWallBreachHost.Instance;
            saveData.houseWallBreaches = host != null ? host.SavePayload() : string.Empty;
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null || string.IsNullOrEmpty(saveData.houseWallBreaches)) return;

            var host = HouseWallBreachHost.EnsureInstance();
            if (host == null)
            {
                if (_loggedMissingHost) return;
                _loggedMissingHost = true;
                Debug.LogWarning(
                    "[HouseWallBreach] cannot restore saved breaches: no live world to create the host in.", this);
                return;
            }

            host.LoadPayload(saveData.houseWallBreaches);
        }
    }
}
