using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Systems
{
    /// <summary>
    ///     Adds <see cref="InventorySaveProvider" /> to the active <see cref="SaveManager" /> without
    ///     editing a scene. Idempotent and logs once; retried on each scene load until a manager exists.
    /// </summary>
    internal static class InventorySaveProviderInstaller
    {
        private static bool _sceneHookInstalled;
        private static bool _installed;
        private static bool _logged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!_sceneHookInstalled)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHookInstalled = true;
            }

            TryInstall();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryInstall();
        }

        private static void TryInstall()
        {
            if (_installed) return;

            var manager = SaveManager.ResolveActive();
            if (manager == null) return;

            if (manager.GetComponent<InventorySaveProvider>() == null)
            {
                manager.gameObject.AddComponent<InventorySaveProvider>();
            }

            _installed = true;
            if (_logged) return;
            _logged = true;
            Debug.Log("[InventorySaveProviderInstaller] Attached InventorySaveProvider to SaveManager '" +
                      manager.name + "'.", manager);
        }
    }
}
