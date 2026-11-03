using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Installs the lazy director factory for <see cref="VfxService" />; logs exactly once per session.</summary>
    public static class VfxBackendBootstrap
    {
        private static bool _logged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSubsystemRegistration()
        {
            _logged = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterBeforeSceneLoad()
        {
            Register();
        }

        private static void Register()
        {
            VfxService.SetBackendFactory(CreateBackend);
        }

        private static IVfxBackend CreateBackend()
        {
            var director = VfxDirector.EnsureCreated();
            if (_logged) return director;

            _logged = true;
            Debug.Log("[Vfx] Director ready.");
            return director;
        }
    }
}
