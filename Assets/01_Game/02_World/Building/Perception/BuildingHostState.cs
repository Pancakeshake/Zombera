// Shared world-state gate and idempotent host creation for the building hosts in this folder (and Fortify/).
// AGENTS.md: world systems never initialise in MainMenu; runtime auto-add must be idempotent and log once.

using UnityEngine;
using Zombera.Core;

namespace Zombera.World.Building
{
    /// <summary>
    ///     Small helper shared by <see cref="StructurePerceptionHost" /> and <c>FortificationHost</c>. It exists so the
    ///     allowed-state rule and the "create the host once" rule live in one place instead of being copied.
    /// </summary>
    public static class BuildingHostState
    {
        /// <summary>LoadingWorld / Playing / Paused are live; Booting and MainMenu are not.</summary>
        public static bool IsWorldLive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }

        /// <summary>
        ///     Creates the single dedicated host object for <typeparamref name="THost" />. Play mode and a live world
        ///     are required, and the caller is expected to have checked <paramref name="existing" /> first, so this
        ///     method is only the one-time auto-add path (it logs once).
        /// </summary>
        public static THost CreateHost<THost>(string objectName, ref bool logged) where THost : MonoBehaviour
        {
            if (!Application.isPlaying || !IsWorldLive()) return null;

            var go = new GameObject(objectName);
            var host = go.AddComponent<THost>();
            if (!logged)
            {
                logged = true;
                Debug.Log("[Building] auto-created " + objectName + " (no scene instance was present).", host);
            }

            return host;
        }
    }
}
