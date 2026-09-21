using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Attaches the owned water stack to a WorldBuilder host and registers it for provisioning.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The registration is what the City-side bootstrap calls, so the City assembly never names a water type. The
    ///     initializer runs before any scene load, so by the time a build session starts the hook is installed.
    ///     </para>
    ///     <para>
    ///     Provisioning is idempotent and never replaces an existing component. That matters because the WorldBuilder's
    ///     serialized renderer slots point at these instances: swapping one would leave the slot referencing a destroyed
    ///     object, which surfaces as water silently not building rather than as an error.
    ///     </para>
    /// </remarks>
    public static class WorldWaterStackRegistration
    {
        /// <summary>
        ///     Installs the provisioner hook for PLAY mode.
        /// </summary>
        /// <remarks>
        ///     <c>BeforeSceneLoad</c> rather than <c>AfterSceneLoad</c>, so the hook exists before any scene's
        ///     <c>Awake</c> can ask for it.
        /// </remarks>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallForPlayMode() => EnsureInstalled();

#if UNITY_EDITOR
        /// <summary>
        ///     Installs the provisioner hook for EDITOR sessions.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This is not redundant with the runtime initializer, and its absence is a bug with a very quiet symptom. A
        ///     World Builder run driven from the editor tooling - the hub, <c>EditorJobQueue</c>, a coast iteration - runs
        ///     the pipeline in EDIT mode, where <c>RuntimeInitializeOnLoadMethod</c> never fires. Without this the hook is
        ///     absent, the bootstrap reports "no water stack registered", and every water stage silently skips: the build
        ///     succeeds, and the map simply has no water in it.
        ///     </para>
        ///     <para>
        ///     <c>InitializeOnLoadMethod</c> runs on every domain reload, and <see cref="EnsureInstalled"/> is idempotent,
        ///     so re-registering the same delegate is a no-op.
        ///     </para>
        /// </remarks>
        [UnityEditor.InitializeOnLoadMethod]
        private static void InstallForEditor() => EnsureInstalled();
#endif

        private static void EnsureInstalled()
        {
            if (WorldWaterStackProvisioner.IsRegistered)
                return;
            WorldWaterStackProvisioner.Register(Provision);
        }

        /// <summary>
        ///     Ensures the water components exist on <paramref name="host"/> and returns them.
        /// </summary>
        public static WorldWaterStackBinding Provision(GameObject host)
        {
            if (host == null)
                return default;

            var system = Ensure<WorldWaterSystem>(host);
            var consumer = Ensure<WaterWeatherConsumer>(host);
            // The authoring source is provisioned alongside the renderer so an authored river set has somewhere to live
            // without the author having to hand-add a component to the right object. It authors nothing until courses are
            // added, which is the valid "no rivers authored" state.
            var authoring = ResolveAuthoringSource(host);

            return new WorldWaterStackBinding(system, system, authoring, consumer);
        }

        /// <summary>
        ///     The authoring source to bind: a hand-added spline source when there is one, otherwise the point-list
        ///     source, which is attached on demand.
        /// </summary>
        /// <remarks>
        ///     The spline source is NEVER auto-added, so finding one means an author put it there on purpose - and a
        ///     drawn course states intent more specifically than an empty point list does. Having both is a mistake
        ///     worth naming rather than quietly resolving, because whichever loses authors nothing and the author
        ///     then sees no water from the component they just configured.
        /// </remarks>
        private static MonoBehaviour ResolveAuthoringSource(GameObject host)
        {
            var spline = host.GetComponent<WorldRiverSplineSource>();
            if (spline == null)
                return Ensure<WorldRiverCourseSource>(host);

            if (host.GetComponent<WorldRiverCourseSource>() != null)
            {
                Debug.LogWarning(
                    "[WorldWaterStackRegistration] Both a WorldRiverSplineSource and a WorldRiverCourseSource sit " +
                    "on this object; the SPLINE source is authoritative, so the point-list courses author nothing. " +
                    "Remove one of the two so it is clear which authors the water.", host);
            }

            return spline;
        }

        private static T Ensure<T>(GameObject host) where T : Component
        {
            var existing = host.GetComponent<T>();
            return existing != null ? existing : host.AddComponent<T>();
        }
    }
}
