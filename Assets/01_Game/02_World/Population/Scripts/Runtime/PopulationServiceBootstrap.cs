using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.Population
{
    /// <summary>
    ///     Installs the population host once per play session. No existing world owner had a cheap session-start
    ///     hook for an optional data layer, so this uses <c>RuntimeInitializeOnLoadMethod</c> and leaves the
    ///     GameManager state gate to <see cref="PopulationService" /> itself. Installation is idempotent and logs
    ///     exactly once; the service never runs in MainMenu.
    /// </summary>
    public static class PopulationServiceBootstrap
    {
        /// <summary>The one name a live or leaked host root must carry.</summary>
        public const string HostName = "~PopulationService";

        /// <summary>
        ///     Hidden from the Hierarchy but saved and destroyed with the play session. Deliberately no
        ///     <see cref="HideFlags.DontSave" />: DontSave objects outlive play mode in the editor, which is how
        ///     one hidden host per play run used to stack up.
        /// </summary>
        private const HideFlags HostHideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable;

        private static bool _installed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            _installed = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAfterSceneLoad()
        {
            Install();
        }

        /// <summary>
        ///     Installs the host, sweeping anything an earlier play session left behind first. Public so the
        ///     EditMode host-lifetime tests can drive the same path without entering play mode.
        /// </summary>
        public static void Install()
        {
            if (_installed && PopulationService.Instance != null) return;
            _installed = true;
            var removed = SweepExistingHosts();
            if (removed > 0)
                Debug.Log("[Population] removed " + removed + " leaked host(s) from earlier play sessions.");
            if (PopulationService.Instance != null) return;
            CreateHost();
        }

        private static void CreateHost()
        {
            var host = new GameObject(HostName) { hideFlags = HostHideFlags };
            // Play-mode-only: DontDestroyOnLoad is a no-op outside play mode, which is where the EditMode
            // host-lifetime tests install the same host.
            if (Application.isPlaying) Object.DontDestroyOnLoad(host);
            host.AddComponent<PopulationService>();
            Debug.Log("[Population] host installed; it waits for GameState.Playing and a stable house registry.", host);
        }

        /// <summary>
        ///     Finds every host, hidden and inactive ones included, and destroys it. Persistent assets (a prefab
        ///     that happens to carry the component) are the only candidates left alone.
        /// </summary>
        private static int SweepExistingHosts()
        {
            var hosts = Resources.FindObjectsOfTypeAll<PopulationService>();
            var removed = 0;
            for (var i = 0; i < hosts.Length; i++)
            {
                var host = hosts[i];
                if (host == null) continue;
#if UNITY_EDITOR
                if (EditorUtility.IsPersistent(host)) continue;
#endif
                var root = host.gameObject;
                root.SetActive(false);
                if (Application.isPlaying) Object.Destroy(root);
                else Object.DestroyImmediate(root);
                removed++;
            }

            if (removed > 0) PopulationService.ClearInstanceOnInstall();
            return removed;
        }
    }
}
