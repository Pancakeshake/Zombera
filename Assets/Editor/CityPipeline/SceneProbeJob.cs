#if UNITY_EDITOR
// SceneProbeJob.cs
// Opens a scene and runs ONE registered world probe against it, as a queued job.
//
// WHY THIS EXISTS. Every probe is written to inspect the BUILT world - CityPrefabRoadNetworkBuilder and its
// CityNamedAreas tree - and that world lives in a 1.87 GB scene. Opening such a scene through an MCP call is the
// exact thing this project has been burned by: the client re-queues and re-executes a call that outruns its
// timeout about ten times, so a slow load becomes ten slow loads. Queueing it means the load happens with no MCP
// request in flight.
//
// WHY THE PROBE IS RE-QUEUED RATHER THAN RUN. A scene load triggers a domain reload, which kills work in
// progress. The probe therefore runs as its OWN job, after the load has settled, and the caller reads
// artifacts/probes/<name>.txt - the same contract every other probe has.
//
// THE SCENE IS NEVER SAVED. A probe is read-only; a save here would write the 1.87 GB file the whole project is
// careful about touching.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Queues "open this scene, then run this probe against it".</summary>
    public static class SceneProbeJob
    {
        /// <summary>The built world, where the city content every content probe measures actually lives.</summary>
        public const string DefaultScenePath = "Assets/00_Scenes/00_Game/World.unity";

        /// <summary>Queues the open, and then the probe. Returns a status string; nothing runs inside the call.</summary>
        public static string QueueOpenThenProbe(string probeName, string scenePath = DefaultScenePath)
        {
            var probe = string.IsNullOrWhiteSpace(probeName) ? WorldProbeCatalog.ListProbe : probeName;
            var path = string.IsNullOrWhiteSpace(scenePath) ? DefaultScenePath : scenePath;

            return EditorJobQueue.TryBegin("open scene then probe:" + probe, () => Run(path, probe), out var error)
                ? "QUEUED 'open scene then probe:" + probe + "' -> " + EditorJobQueue.StatusPath
                : "REFUSED: " + error;
        }

        private static EditorJobResult Run(string scenePath, string probeName)
        {
            if (!System.IO.File.Exists(scenePath))
                return EditorJobResult.Failure("scene not found at '" + scenePath + "'");

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("opened '" + scenePath + "' but it did not load");

            // The probe is its OWN job, so it runs after the load and its own domain reload have settled.
            if (!WorldProbeRunner.Start(probeName, out var probeError))
            {
                return EditorJobResult.Failure(
                    "loaded '" + scene.name + "' but could not queue probe '" + probeName + "': " + probeError);
            }

            return EditorJobResult.Success(
                "opened '" + scene.name + "' (" + scene.rootCount + " root objects) and queued probe '" + probeName +
                "'; read " + WorldProbeRunner.ReportPath(probeName) + ". The scene was NOT saved.");
        }
    }
}
#endif
