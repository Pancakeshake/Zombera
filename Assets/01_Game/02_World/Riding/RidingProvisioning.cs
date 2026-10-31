// Scope: find-or-create the riding host on the world runtime root, kept out of WorldRuntimeProvisioner.
using UnityEngine;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Adopts a scene-wired <see cref="RidingService"/> on the runtime root, or adds one there.
    ///     Idempotent: re-provisioning finds the component and never adds a second. Extracted from
    ///     <c>WorldRuntimeProvisioner</c> so that provisioner stays below 500 lines.
    /// </summary>
    internal static class RidingProvisioning
    {
        private const string RuntimeRootName = "RuntimeWorldSystems";

        private static bool _logged;

        /// <summary>Ensures the root exists and returns its riding service, creating it only when absent.</summary>
        public static RidingService Ensure(ref GameObject runtimeRoot)
        {
            EnsureRuntimeRoot(ref runtimeRoot);

            var service = runtimeRoot.GetComponent<RidingService>();
            if (service == null) service = runtimeRoot.AddComponent<RidingService>();

            if (_logged) return service;

            _logged = true;
            Debug.Log("[Riding] riding service provisioned on '" + service.gameObject.name + "'.", service);
            return service;
        }

        private static void EnsureRuntimeRoot(ref GameObject runtimeRoot)
        {
            if (runtimeRoot != null) return;

            runtimeRoot = GameObject.Find(RuntimeRootName);
            if (runtimeRoot == null) runtimeRoot = new GameObject(RuntimeRootName);
        }
    }
}
