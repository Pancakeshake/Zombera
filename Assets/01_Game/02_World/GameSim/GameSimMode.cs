using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;

namespace Zombera.World.GameSim
{
    /// <summary>Command-line switch and one-time bootstrap for the game-sim play mode.</summary>
    public static class GameSimMode
    {
        public static bool Requested;
        public static bool Route;
        public static float RouteSeconds = 120f;
        public static string OutDir;
        public static bool Finished;
        public static string ReportPath;

        private static GameSimDirector _director;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            ParseCommandLine();

#if !UNITY_EDITOR
            if (!Requested) return;

            var host = new GameObject("GameSimBootstrap");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<PlayingPoller>();
#endif
        }

        /// <summary>Reads -gamesim, -gamesim-route, -gamesim-seconds and -gamesim-out.</summary>
        public static void ParseCommandLine()
        {
            Requested = false;
            Route = false;
            RouteSeconds = 120f;
            Finished = false;
            ReportPath = null;
            OutDir = Path.Combine(Application.persistentDataPath, "gamesim");

            var args = System.Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-gamesim":
                        Requested = true;
                        break;
                    case "-gamesim-route":
                        Requested = true;
                        Route = true;
                        break;
                    case "-gamesim-seconds":
                        if (i + 1 < args.Length &&
                            float.TryParse(args[i + 1], NumberStyles.Float,
                                CultureInfo.InvariantCulture, out var seconds))
                        {
                            RouteSeconds = Mathf.Max(1f, seconds);
                            i++;
                        }
                        break;
                    case "-gamesim-out":
                        if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                        {
                            OutDir = args[i + 1];
                            i++;
                        }
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(OutDir))
                OutDir = Path.Combine(Application.persistentDataPath, "gamesim");
        }

        /// <summary>Creates the runtime director once. Idempotent; logs only the first time.</summary>
        public static void Begin()
        {
            if (_director != null) return;

            _director = UnityEngine.Object.FindFirstObjectByType<GameSimDirector>(FindObjectsInactive.Include);
            if (_director != null) return;

            var root = new GameObject("GameSim");
            var active = SceneManager.GetActiveScene();
            if (active.IsValid()) SceneManager.MoveGameObjectToScene(root, active);

            _director = root.AddComponent<GameSimDirector>();
            Debug.Log("[GameSim] begin route=" + Route + " seconds=" + RouteSeconds +
                      " out=" + OutDir);
        }

#if !UNITY_EDITOR
        private sealed class PlayingPoller : MonoBehaviour
        {
            private float _nextPollAt;

            private void Update()
            {
                if (Time.unscaledTime < _nextPollAt) return;
                _nextPollAt = Time.unscaledTime + 0.5f;

                if (!GameManager.HasInstance || GameManager.Instance.CurrentState != GameState.Playing) return;

                Begin();
                Destroy(gameObject);
            }
        }
#endif
    }
}
