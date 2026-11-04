// Code-created session host for landscaping. Scenes are never saved, so LandscapingRuntime is never
// wired into one: this static bootstrap installs it when GameManager enters a world session and destroys
// it when the game returns to MainMenu. It hooks the state-change event GameManager already publishes on
// the CoreEventBus (GameEvents.cs:217, published from GameManager.Lifecycle.cs:246) and the scene-loaded
// event; there is no Update and therefore no per-frame scene scan.
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public static class LandscapingRuntimeBootstrap
    {
        /// <summary>The one name the session host carries, so a leaked host is identifiable.</summary>
        public const string HostName = "LandscapingRuntime";

        private static CoreEventBus _bus;
        private static LandscapingRuntime _destroying;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAfterSceneLoad()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TrySubscribeToStateChanges();
            Evaluate();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _ = scene;
            _ = mode;
            TrySubscribeToStateChanges();
            // A host created on LoadingWorld can predate the world scene's tile stream; binding again here
            // is what lets it subscribe without polling. Idempotent inside the runtime.
            Evaluate();
        }

        private static void OnGameStateChanged(GameStateChangedEvent changed)
        {
            _ = changed;
            Evaluate();
        }

        /// <summary>
        ///     Subscribes once to the live bus. A replaced bus is dropped and the new one subscribed; this is
        ///     the only place the bootstrap ever looks for the bus, and it runs on install/scene load only.
        /// </summary>
        private static void TrySubscribeToStateChanges()
        {
            var bus = CoreEventBus.Instance;
            if (bus == null || ReferenceEquals(bus, _bus))
            {
                return;
            }

            if (_bus != null)
            {
                _bus.Unsubscribe<GameStateChangedEvent>(OnGameStateChanged);
            }

            _bus = bus;
            _bus.Subscribe<GameStateChangedEvent>(OnGameStateChanged);
        }

        private static void Evaluate()
        {
            var phase = CurrentPhase();
            if (phase == LandscapingSessionPhase.None)
            {
                return;
            }

            var runtime = ResolveRuntime();
            var action = LandscapingSessionLifecycle.Decide(phase, runtime != null);
            if (action == LandscapingSessionAction.Destroy)
            {
                DestroyRuntime(runtime);
                return;
            }

            if (action == LandscapingSessionAction.Create)
            {
                CreateRuntime();
                return;
            }

            // World session already up. Re-bind: the tile stream may have arrived after the host.
            if (runtime != null)
            {
                runtime.BindToWorldSession();
            }
        }

        private static LandscapingSessionPhase CurrentPhase()
        {
            var manager = GameManager.Instance;
            if (manager == null)
            {
                return LandscapingSessionPhase.None;
            }

            switch (manager.CurrentState)
            {
                case GameState.MainMenu:
                    return LandscapingSessionPhase.MainMenu;
                case GameState.LoadingWorld:
                    return LandscapingSessionPhase.LoadingWorld;
                case GameState.Playing:
                    return LandscapingSessionPhase.Playing;
                case GameState.Paused:
                    return LandscapingSessionPhase.Paused;
                default:
                    return LandscapingSessionPhase.None;
            }
        }

        private static LandscapingRuntime CreateRuntime()
        {
            var existing = ResolveRuntime();
            if (existing != null)
            {
                return existing;
            }

            var host = new GameObject(HostName);
            // World-session systems that are created from code are persistent: PopulationService installs
            // itself with DontDestroyOnLoad (PopulationServiceBootstrap.cs:60). It is safe here because the
            // MainMenu transition destroys it explicitly, and it lets the host outlive the loading scene
            // that is replaced by the world scene during LoadingWorld.
            if (Application.isPlaying)
            {
                Object.DontDestroyOnLoad(host);
            }

            var runtime = host.AddComponent<LandscapingRuntime>();
            // The L4 order shell is code-created like the host: no scene or prefab is touched, and it is
            // destroyed with the host on MainMenu. It reads unit selection and world state itself.
            host.AddComponent<LandscapeOrderShell>();
            Debug.Log("[Landscaping] runtime created by bootstrap for the world session.", host);
            return runtime;
        }

        private static void DestroyRuntime(LandscapingRuntime runtime)
        {
            if (runtime == null)
            {
                return;
            }

            var host = runtime.gameObject;
            // Destroy is deferred to the end of the frame. Remember the doomed host so a transition back
            // into LoadingWorld in that same frame creates a new one instead of reusing a corpse.
            _destroying = runtime;
            if (Application.isPlaying)
            {
                Object.Destroy(host);
            }
            else
            {
                Object.DestroyImmediate(host);
            }

            Debug.Log("[Landscaping] runtime destroyed on MainMenu; the next session starts clean.", host);
        }

        /// <summary>
        ///     Answers "does a host already exist?" from the runtime's own static first, then one
        ///     FindFirstObjectByType on a state transition/scene load. Never called per frame.
        /// </summary>
        private static LandscapingRuntime ResolveRuntime()
        {
            var instance = LandscapingRuntime.Instance;
            if (instance != null && !ReferenceEquals(instance, _destroying))
            {
                return instance;
            }

            var found = Object.FindFirstObjectByType<LandscapingRuntime>(FindObjectsInactive.Include);
            return ReferenceEquals(found, _destroying) ? null : found;
        }
    }
}
