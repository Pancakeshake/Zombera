// Install half of FarmWorldHost: one idempotent world-session host, never created in the main menu.
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Needs;

namespace Zombera.World.Farming
{
    public sealed partial class FarmWorldHost
    {
        private const string RootName = "[FarmWorldHost]";

        private static bool _loggedInstall;
        private static bool _sceneHooked;
        private static bool _stateHooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            NeedsSwitch.Enabled = NeedsSwitch.DefaultEnabled;
            _loggedInstall = false;
            _loggedCappedBodyCatchUp = false;
            _sceneHooked = false;
            _stateHooked = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!_sceneHooked)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHooked = true;
            }

            HookGameState();
            TryInstall();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryInstall();
        }

        private static void HookGameState()
        {
            if (_stateHooked || CoreEventBus.Instance == null)
            {
                return;
            }

            CoreEventBus.Instance.Subscribe<GameStateChangedEvent>(OnGameStateChanged);
            _stateHooked = true;
        }

        private static void OnGameStateChanged(GameStateChangedEvent evt)
        {
            if (EndsSession(evt) && _instance != null)
            {
                _instance.EndSession();
            }

            if (IsWorldAllowed(evt.NewState))
            {
                EnsureInstalled();
            }
        }

        // LoadGame and StartNewGame can run from inside a world without passing through the menu.
        private static bool EndsSession(GameStateChangedEvent evt)
        {
            if (evt.NewState == GameState.MainMenu)
            {
                return true;
            }

            return evt.NewState == GameState.LoadingWorld &&
                   (evt.PreviousState == GameState.Playing || evt.PreviousState == GameState.Paused);
        }

        private static void TryInstall()
        {
            HookGameState();
            if (IsWorldAllowed())
            {
                EnsureInstalled();
            }
        }

        /// <summary>
        ///     Idempotent; returns null in the menu or before a world state exists. The live host is reused
        ///     across a menu return, so an existing instance must rebuild its world before it is handed back.
        /// </summary>
        public static FarmWorldHost EnsureInstalled()
        {
            if (_instance != null)
            {
                _instance.EnsureWorld();
                return _instance;
            }

            if (!IsWorldAllowed())
            {
                return null;
            }

            var existing = FindFirstObjectByType<FarmWorldHost>(FindObjectsInactive.Include);
            if (existing != null)
            {
                _instance = existing;
                return existing;
            }

            var root = new GameObject(RootName);
            DontDestroyOnLoad(root);
            var host = root.AddComponent<FarmWorldHost>();
            if (!_loggedInstall)
            {
                _loggedInstall = true;
                Debug.Log("[FarmWorldHost] Installed for the world session; farm work runs on the game clock.", root);
            }

            return host;
        }

        private static bool IsWorldAllowed()
        {
            if (!GameManager.HasInstance)
            {
                return false;
            }

            return IsWorldAllowed(GameManager.Instance.CurrentState);
        }

        private static bool IsWorldAllowed(GameState state)
        {
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
