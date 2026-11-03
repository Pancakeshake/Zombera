// Scope: F1b-1 world fire - one idempotent installation point for the live VFX, SFX and building ports.
using UnityEngine;
using Zombera.Core;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Installs the real adapters only where <see cref="FirePorts" /> still holds its null
    ///     implementation, so a test or another owner that set a port first keeps it. Installation is
    ///     world-gated and logs once; repeated calls are inert.
    /// </summary>
    public static class FireAdapters
    {
        private static IFireVisualPort _visual;
        private static IFireAudioPort _audio;
        private static IFireStructureLitPort _structureLit;
        private static bool _installationLogged;

        /// <summary>
        ///     Fills the three null ports only in play mode while the world gate allows installation.
        ///     EditMode and a closed gate return without installing anything, so no live service is touched.
        /// </summary>
        public static void InstallDefaults()
        {
            // In play mode this is the same gate VfxService uses: a real MainMenu session is refused,
            // while a dev scene without a GameManager is allowed. EditMode has no live game state, and
            // installing there would let the next ignition reach the real services and the open scene.
            if (!Application.isPlaying || !WorldSessionGate.IsAllowed) return;

            InstallDefaultsCore();
        }

        /// <summary>
        ///     Test-only seam: the same installation without the play-mode check. Only
        ///     FireAdaptersInstallTests may call it, and it must not be used to exercise live services.
        /// </summary>
        internal static void InstallDefaultsForTests()
        {
            InstallDefaultsCore();
        }

        private static void InstallDefaultsCore()
        {
            var installed = false;
            if (FirePorts.IsNullPort(FirePorts.Visual))
            {
                _visual ??= new FireVfxAdapter();
                FirePorts.Visual = _visual;
                installed = true;
            }

            if (FirePorts.IsNullPort(FirePorts.Audio))
            {
                _audio ??= new FireSfxAdapter();
                FirePorts.Audio = _audio;
                installed = true;
            }

            if (FirePorts.IsNullPort(FirePorts.StructureLit))
            {
                _structureLit ??= new FireStructureLitAdapter();
                FirePorts.StructureLit = _structureLit;
                installed = true;
            }

            if (!installed || _installationLogged) return;

            _installationLogged = true;
            Debug.Log("[FireAdapters] Installed the default VFX, SFX and structure-lit ports.");
        }
    }
}
