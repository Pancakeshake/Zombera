// Installs the economy host once per play session, after the first scene load.
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Zombera.World.Economy.UI;

namespace Zombera.Economy.Host
{
    /// <summary>
    ///     Mirrors <c>PopulationServiceBootstrap</c>: one hidden host object, idempotent install, one log line.
    ///     The host itself gates every world action on GameManager.Instance.CurrentState.
    /// </summary>
    public static class EconomyServiceBootstrap
    {
        /// <summary>The one name a live or leaked host root must carry.</summary>
        public const string HostName = "~EconomyService";

        /// <summary>
        ///     Hidden from the Hierarchy but saved and destroyed with the play session. Deliberately no
        ///     <see cref="HideFlags.DontSave" />: DontSave objects outlive play mode in the editor, which is how
        ///     the E4 probe left a <c>~EconomyService</c> root behind.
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
        ///     Installs the host, sweeping anything an earlier play session left behind first. Public so a
        ///     probe or an EditMode test can drive the same path without entering play mode.
        /// </summary>
        public static void Install()
        {
            if (_installed && EconomyService.Instance != null) return;
            _installed = true;
            var removed = SweepExistingHosts();
            if (removed > 0)
                Debug.Log("[Economy] removed " + removed + " leaked host(s) from earlier play sessions.");
            if (EconomyService.Instance != null) return;
            CreateHost();
        }

        private static void CreateHost()
        {
            var host = new GameObject(HostName) { hideFlags = HostHideFlags };
            // Play-mode-only: DontDestroyOnLoad is a no-op outside play mode, which is where a
            // probe or EditMode install drives the same path.
            if (Application.isPlaying) Object.DontDestroyOnLoad(host);
            host.AddComponent<EconomyService>();
            host.AddComponent<LootBodyInteractionProvider>();
            host.AddComponent<TradeWindow>();
            Debug.Log("[Economy] host installed; it waits for LoadingWorld/Playing before bootstrapping.", host);
        }

        /// <summary>
        ///     Finds every host, hidden and inactive ones included, and destroys it. Persistent assets (a prefab
        ///     that happens to carry the component) are the only candidates left alone.
        /// </summary>
        private static int SweepExistingHosts()
        {
            var hosts = Resources.FindObjectsOfTypeAll<EconomyService>();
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

            if (removed > 0) EconomyService.ClearInstanceOnInstall();
            return removed;
        }
    }
}
