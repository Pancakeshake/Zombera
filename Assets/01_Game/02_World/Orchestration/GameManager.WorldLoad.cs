using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using Zombera.Characters;
using Zombera.UI;
using Zombera.UI.Menus;
using Zombera.World;
using Zombera.World.City;

namespace Zombera.Core
{
    public sealed partial class GameManager
    {
        [Tooltip("Yield one frame before queueing the World load. The load is started from the Loading scene's " +
                 "sceneLoaded callback, inside the synchronous LoadScene's preload flush; without the yield the whole " +
                 "World load and activation complete in that one frame. Off only to A/B the old path " +
                 "(PlayTestHarness.ArmWithGameManagerFlag).")]
        [SerializeField] private bool deferWorldLoadPastSceneLoadedFrame = true;

        private IEnumerator LoadWorldSceneAsync(string targetWorldSceneName)
        {
            _worldLoadInProgress = true;

            // Leave the frame that started us. This coroutine is started from the Loading scene's sceneLoaded
            // callback, which Unity raises INSIDE the synchronous LoadScene's preload flush; anything queued before
            // the first yield (the catalog LoadAsync, the World LoadSceneAsync) is swept into that flush and the
            // whole World load + integration completes in one frame. One yield queues them as real async work.
            if (deferWorldLoadPastSceneLoadedFrame)
                yield return null;

            // [AB F1]
            if (LoadFlowAb.IsOn("F1"))
                StreamedCityCatalogPreloader.Begin(WorldManager.DefaultStreamedCityCatalogResourcesPath);
            // [/AB F1]

            var loadCompleted = false;
            LoadingScreenOverlay.Show("Loading world scene...");
            LoadingScreenOverlay.BeginStep("Loading world scene (load + integration)");
            var displayedProgress = LoadingProgressPrepareWorldLoad;
            LoadingScreenOverlay.SetProgress(displayedProgress, "Loading world scene...");

            // Untested lever, measured by A/B - see useAggressiveBackgroundLoadingPriority. Captured before the try
            // so the finally can always put it back, even on the failure paths.
            var previousBackgroundLoadingPriority = Application.backgroundLoadingPriority;

            try
            {
                if (useAggressiveBackgroundLoadingPriority)
                    Application.backgroundLoadingPriority = ThreadPriority.High;

                var loadOperation = SceneManager.LoadSceneAsync(targetWorldSceneName, LoadSceneMode.Single);

                if (loadOperation == null)
                {
                    yield return RecoverFromWorldLoadFailure(
                        $"LoadSceneAsync returned null for world scene '{targetWorldSceneName}'.");
                    yield break;
                }

                // Keep the loading scene visible until world data is ready to activate.
                loadOperation.allowSceneActivation = false;

                var loadStartedAt = Time.unscaledTime;

                // WALL CLOCK. Time.unscaledTime only advances on a completed frame, so the timeout below cannot
                // fire while the load itself blocks - and on the production world it blocks for minutes. This is
                // the number that was missing: it is Unity's own scene load PLUS integration, during which the
                // scene's Awake/OnEnable run (roads and the player spawner log from inside this loop).
                var loadWallClockStart = Time.realtimeSinceStartup;
                var loadTimeoutSeconds = Mathf.Max(5f, worldSceneLoadTimeoutSeconds);

                while (loadOperation.progress < 0.9f)
                {
                    if (Time.unscaledTime - loadStartedAt >= loadTimeoutSeconds)
                    {
                        yield return RecoverFromWorldLoadFailure(
                            $"Timed out loading world scene '{targetWorldSceneName}' before activation.");
                        yield break;
                    }

                    var normalized = Mathf.Clamp01(loadOperation.progress / 0.9f);
                    var targetProgress = Mathf.Lerp(LoadingProgressSceneLoadStart, LoadingProgressSceneLoadEnd, normalized);
                    displayedProgress =
                        Mathf.MoveTowards(displayedProgress, targetProgress, Time.unscaledDeltaTime * 0.70f);
                    LoadingScreenOverlay.SetProgress(displayedProgress, "Loading world scene...");
                    yield return null;
                }

                var loadBlockedSeconds = Mathf.Max(0f, Time.realtimeSinceStartup - loadWallClockStart);
                LoadingScreenOverlay.SetStepDetail("scene load + integration took " +
                                                   loadBlockedSeconds.ToString("F1") + "s");

                if (loadBlockedSeconds >= loadTimeoutSeconds)
                {
                    Debug.LogWarning(
                        "[GameManager] Loading world scene '" + targetWorldSceneName + "' took " +
                        loadBlockedSeconds.ToString("F1") + "s, over the " +
                        loadTimeoutSeconds.ToString("F1") + "s load timeout. The timeout cannot fire while the " +
                        "main thread is blocked in the load, so the cost is reported here instead of enforced. " +
                        "Unity reports this span as scene Integration, and the scene's own Awake/OnEnable run " +
                        "inside it - compare against the scene's object count before blaming a single system.",
                        this);
                }

                var minimumDuration = Mathf.Max(0f, minimumLoadingScreenSeconds);
                var elapsed = 0f;
                var finalizeStartProgress = displayedProgress;

                LoadingScreenOverlay.BeginStep("Preparing world data");

                while (elapsed < minimumDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    var t = minimumDuration > 0f ? Mathf.Clamp01(elapsed / minimumDuration) : 1f;
                    displayedProgress = Mathf.Lerp(finalizeStartProgress, LoadingProgressSceneDataPrepEnd, t);
                    LoadingScreenOverlay.SetProgress(displayedProgress, "Preparing world data...");
                    yield return null;
                }

                yield return null;
                displayedProgress = Mathf.Max(displayedProgress, LoadingProgressSceneActivationStart);

                // HONEST LABEL. Unity's scene activation is one uninterruptible operation: from the assignment
                // below until isDone, no frame completes, so neither this loop nor the loading screen can run.
                // Saying "no progress is available" is the truth; the old label implied a normal step and read
                // as a hang once activation began to take minutes.
                LoadingScreenOverlay.BeginStep("Activating world scene (Unity activation - not interruptible)");
                LoadingScreenOverlay.SetProgress(displayedProgress, "Activating world scene...");

                // Avoid one-frame duplicate UGUI EventSystem overlap during async scene activation.
                DisableUnityUiEventSystemsForSceneTransition();

                // NO-PROGRESS WINDOW, not a wall-clock limit. The old loop summed unscaledDeltaTime and threw
                // away an activation still running at 30 s, which is how a slow load ended up back at the menu.
                // The watchdog trips only when a frame shows no evidence of work; the wall clock is kept solely
                // to report how long an uninterruptible activation took.
                var activationWallClockStart = Time.realtimeSinceStartup;
                loadOperation.allowSceneActivation = true;

                var activationElapsed = 0f;
                var activationTimeoutSeconds = Mathf.Max(2f, worldSceneActivationTimeoutSeconds);
                var watchdog = new WorldSceneActivationWatchdog(activationTimeoutSeconds);

                while (!loadOperation.isDone)
                {
                    activationElapsed += Time.unscaledDeltaTime;
                    if (watchdog.Tick(Time.unscaledDeltaTime, loadOperation.progress,
                            Profiler.GetTotalAllocatedMemoryLong()))
                    {
                        yield return RecoverFromWorldLoadFailure(
                            $"World scene '{targetWorldSceneName}' activation is stuck: no progress for " +
                            $"{watchdog.SecondsSinceEvidence:F1}s (activation has run {Time.realtimeSinceStartup - activationWallClockStart:F1}s).");
                        yield break;
                    }

                    var activationTarget = Mathf.Lerp(
                        LoadingProgressSceneActivationStart,
                        LoadingProgressSceneActivationEnd,
                        Mathf.Clamp01(activationElapsed / 0.75f));
                    displayedProgress = Mathf.Max(displayedProgress, activationTarget);
                    LoadingScreenOverlay.SetProgress(displayedProgress, "Activating world scene...");
                    yield return null;
                }

                // Report the REAL activation cost. A failure here is not raised on purpose: the scene has
                // already activated successfully, and discarding a good load because it was slow would be
                // worse than naming the cost. This is the number that was invisible before.
                var activationBlockedSeconds = Mathf.Max(0f, Time.realtimeSinceStartup - activationWallClockStart);
                if (activationBlockedSeconds >= activationTimeoutSeconds)
                {
                    Debug.LogWarning(
                        "[GameManager] World scene activation blocked the main thread for " +
                        activationBlockedSeconds.ToString("F1") + "s, over the " +
                        activationTimeoutSeconds.ToString("F1") + "s no-progress window. That window is not a " +
                        "wall-clock limit: activation is uninterruptible, so a slow activation is reported here " +
                        "and never abandoned. It fails only when many frames in a row show no evidence of work - no scene " +
                        "progress, no 16 MiB allocation change, and no second-long frame while memory is " +
                        "unreadable. Compare this number against the scene's object count before assuming the " +
                        "activation itself is the problem.",
                        this);
                }

                LoadingScreenOverlay.SetProgress(Mathf.Max(displayedProgress, LoadingProgressSceneLoaded),
                    "activation blocked " + activationBlockedSeconds.ToString("F1") + "s");
                loadCompleted = true;
            }
            finally
            {
                _worldLoadInProgress = false;

                // Always restore: a High background loading priority left on after the load would contend with the
                // gameplay frame it was only ever meant to shorten.
                Application.backgroundLoadingPriority = previousBackgroundLoadingPriority;

                if (!loadCompleted)
                    LoadingScreenOverlay.Hide();
            }
        }

        private IEnumerator RecoverFromWorldLoadFailure(string reason)
        {
            var message = string.IsNullOrWhiteSpace(reason)
                ? "World load failed."
                : reason.Trim();
            Debug.LogError("[GameManager] " + message, this);

            ClearPendingSessionRequest();
            LoadingScreenOverlay.Show("World load failed.");
            LoadingScreenOverlay.SetProgress(1f, "World load failed. Returning to main menu...");
            yield return LoadingScreenOverlay.WaitForVisualProgress(1f, 1.5f);
            LoadingScreenOverlay.Hide();

            ReleaseWorldSessionObjects();
            SetGameState(GameState.MainMenu);
            ReturnToMainMenuSceneAfterFailure("world load failure");
        }

        private void HandleWorldSessionStartupFailure(string reason)
        {
            var message = string.IsNullOrWhiteSpace(reason)
                ? "World session startup failed."
                : reason.Trim();
            Debug.LogError("[GameManager] " + message, this);

            ClearPendingSessionRequest();
            _worldLoadInProgress = false;
            LoadingScreenOverlay.Hide();

            ReleaseWorldSessionObjects();
            SetGameState(GameState.MainMenu);
            ReturnToMainMenuSceneAfterFailure("world session startup");
        }

        /// <summary>
        ///     Hands back everything the world session borrowed that outlives the world scene.
        /// </summary>
        /// <remarks>
        ///     Called from every path that leaves a world session, because the camera the world session adopts is a
        ///     <c>DontDestroyOnLoad</c> child of the GameManager that the main menu then REUSES, and the portrait
        ///     studio makes itself persistent too. Left alone, the camera keeps a follow component pointing at a
        ///     destroyed player and stays at the world spawn - so the menu renders from kilometres away - and the
        ///     studio stays parked at its own far offset. See
        ///     <c>PlayerSpawnWiringService.UnbindWorldCamera</c> and
        ///     <c>PortraitStudioManager.DestroyRuntimeInstance</c>.
        /// </remarks>
        private void ReleaseWorldSessionObjects()
        {
            // null lets the wiring service use the camera it captured when it normalized one, which is the only
            // camera the world session is allowed to have changed.
            PlayerSpawnWiringService.UnbindWorldCamera(null);
            Zombera.UI.SquadManagement.PortraitStudioManager.DestroyRuntimeInstance();
        }

        private void ReturnToMainMenuSceneAfterFailure(string failureContext)
        {
            if (string.IsNullOrWhiteSpace(mainMenuSceneName)
                || !Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            {
                Debug.LogError(
                    $"[GameManager] Cannot recover from {failureContext}: main menu scene '{mainMenuSceneName}' is not loadable.",
                    this);
                return;
            }

            var activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, mainMenuSceneName, StringComparison.OrdinalIgnoreCase))
                return;

            DisableUnityUiEventSystemsForSceneTransition();
            SceneManager.LoadScene(mainMenuSceneName, LoadSceneMode.Single);
        }

        private void TryLoadMainMenuSceneOnInitialize()
        {
            if (!loadMainMenuSceneOnInitialize || autoStartSessionForTesting ||
                string.IsNullOrWhiteSpace(mainMenuSceneName)) return;

            var activeScene = SceneManager.GetActiveScene();

            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, mainMenuSceneName, StringComparison.OrdinalIgnoreCase)) return;

            if (IsWorldScene(activeScene)
                && (!loadMainMenuWhenInitialSceneIsWorld || autoStartSessionForTesting))
                return;

            if (!Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            {
                Debug.LogWarning(
                    $"[GameManager] Main menu scene '{mainMenuSceneName}' is not in Build Settings; cannot switch away from '{activeScene.name}'.",
                    this);
                return;
            }

            DisableUnityUiEventSystemsForSceneTransition();

            SceneManager.LoadScene(mainMenuSceneName);
        }

        private bool TryLoadLoadingSceneForSessionStart()
        {
            if (!useIntermediateLoadingScene || string.IsNullOrWhiteSpace(loadingSceneName)) return false;

            if (!Application.CanStreamedLevelBeLoaded(loadingSceneName))
            {
                Debug.LogWarning(
                    $"[GameManager] Loading scene '{loadingSceneName}' is not in Build Settings. Falling back to direct world load.",
                    this);
                return false;
            }

            var activeScene = SceneManager.GetActiveScene();

            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, loadingSceneName, StringComparison.OrdinalIgnoreCase)) return false;

            DisableUnityUiEventSystemsForSceneTransition();
            SceneManager.LoadScene(loadingSceneName, LoadSceneMode.Single);
            return true;
        }

        private void BeginPendingWorldLoadOrSession()
        {
            if (!HasPendingSessionRequest()) return;

            LoadingScreenOverlay.SetProgress(LoadingProgressPrepareWorldLoad, "Preparing world load...");

            if (TryLoadWorldSceneForSessionStart()) return;

            var activeScene = SceneManager.GetActiveScene();

            if (!IsWorldScene(activeScene))
            {
                StartCoroutine(RecoverFromWorldLoadFailure(
                    "No loadable world scene is available. Returning to main menu."));
                return;
            }

            TryFinalizePendingWorldSession(activeScene);
        }

        private bool TryLoadWorldSceneForSessionStart()
        {
            if (!loadWorldSceneOnSessionStart) return false;

            if (!TryResolveLoadableWorldScene(out var targetWorldSceneName, out var usedFallback))
            {
                Debug.LogError(
                    $"[GameManager] No loadable world scene found. Checked {GetWorldSceneCandidatesSummary()}.", this);
                return false;
            }

            if (usedFallback)
                Debug.LogWarning(
                    $"[GameManager] Configured world scene '{worldSceneName}' was not loadable. Using '{targetWorldSceneName}' instead.",
                    this);

            if (_worldLoadInProgress) return true;

            var activeScene = SceneManager.GetActiveScene();

            if (activeScene.IsValid() &&
                string.Equals(activeScene.name, targetWorldSceneName, StringComparison.OrdinalIgnoreCase)) return false;

            worldSceneName = targetWorldSceneName;
            StartCoroutine(LoadWorldSceneAsync(targetWorldSceneName));
            return true;
        }
    }

    // [AB F1]
    /// <summary>
    ///     Owns the asynchronous preload of <see cref="StreamedCityCatalog" /> for the world-session load.
    /// </summary>
    /// <remarks>
    ///     The catalog is 27 KB but hard-references 96 prefabs (48 city + 48 proxy), so a synchronous
    ///     <c>Resources.Load</c> deserialises that whole graph on the world scene's integration frame - measured
    ///     at 5,482 / 4,974 ms inside <c>WorldManager.Awake</c>. GameManager already owns the world-session load
    ///     (AGENTS.md section 3), so it starts this request while the Loading scene is active and the loader is
    ///     still yielding. <see cref="WorldManager.ResolveRuntimeReferences" /> takes the completed asset when it
    ///     is resident and keeps a synchronous fallback otherwise, so a missed deadline costs exactly what the
    ///     load costs today and can never fail the session. Unreachable when F1 is off: <see cref="Begin" /> and
    ///     its caller are both gated by <see cref="LoadFlowAb" />.
    /// </remarks>
    internal static class StreamedCityCatalogPreloader
    {
        private static ResourceRequest _request;

        /// <summary>Starts the one preload for this session. Safe to call on every world load.</summary>
        public static void Begin(string resourcesPath)
        {
            if (!LoadFlowAb.IsOn("F1")) return;
            if (_request != null || string.IsNullOrEmpty(resourcesPath)) return;

            _request = Resources.LoadAsync<StreamedCityCatalog>(resourcesPath);
        }

        /// <summary>The catalog once its request has completed; otherwise null (caller keeps the sync load).</summary>
        public static StreamedCityCatalog TryTakeCompleted()
        {
            var request = _request;
            if (request == null || !request.isDone) return null;

            _request = null;
            return request.asset as StreamedCityCatalog;
        }
    }
    // [/AB F1]
}
