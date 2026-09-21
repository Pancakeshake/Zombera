#if UNITY_EDITOR
// SceneDirtiness.cs
// Clears loaded scenes' dirty flags IN MEMORY so editor tooling whose precondition is "no unsaved changes"
// (notably the Test Runner) can run without saving.
//
// WHY THIS EXISTS: World_Gen.unity must never be saved - it is ~1.7 GB and regenerated - but every world
// build leaves it dirty, so `tests-run` refuses to start after any build. The public API has no way to clear
// the flag (only MarkSceneDirty / MarkAllScenesDirty), but EditorSceneManager does implement an internal
// static ClearSceneDirtiness(Scene). Calling it discards nothing that is not regenerable and touches no file.
//
// Usage over MCP (a queued job or a short script-execute - it is O(scenes), not real work):
//     Zombera.Editor.SceneDirtiness.ClearAll();

using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>In-memory clearing of scene dirty flags, so tooling can run without saving scenes.</summary>
    public static class SceneDirtiness
    {
        private const string ClearMethodName = "ClearSceneDirtiness";

        private static MethodInfo _clear;

        /// <summary>
        ///     Clears the dirty flag on every loaded scene. Never saves and never unloads, so unsaved work is
        ///     discarded from the flag's point of view but the in-memory scene is untouched.
        /// </summary>
        /// <returns>Number of scenes whose flag was cleared, or -1 if the internal API is unavailable.</returns>
        public static int ClearAll()
        {
            _clear ??= typeof(EditorSceneManager).GetMethod(
                ClearMethodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (_clear == null)
            {
                Debug.LogWarning(
                    "[SceneDirtiness] EditorSceneManager." + ClearMethodName +
                    " not found; a Unity upgrade may have removed it. Scenes stay dirty.");
                return -1;
            }

            var cleared = 0;
            var scenes = SceneManager.sceneCount;
            for (var i = 0; i < scenes; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || !scene.isDirty)
                    continue;
                _clear.Invoke(null, new object[] { scene });
                cleared++;
            }

            return cleared;
        }

        /// <summary>
        ///     The Test Runner guard: clears every dirty flag in memory and logs one line saying what it did.
        /// </summary>
        /// <remarks>
        ///     CALL IT AT BOTH ENDS OF A TEST RUN. Before the run, because the framework refuses to start while any
        ///     open scene is dirty and otherwise puts up a save prompt. And again when the run FINISHES, because the
        ///     tests dirty the scene they ran in - which is what makes the prompt come back on the next run, so
        ///     clearing only the first time looks like the fix and is not.
        ///     <para>
        ///     Nothing is saved, nothing is unloaded and no file is touched: only the flag changes. World_Gen.unity
        ///     must never be written (it is ~1.7 GB and fully regenerated), so a prompt here is not a nuisance to be
        ///     clicked away - accepting it would commit a 1.7 GB scene to disk.
        ///     </para>
        /// </remarks>
        /// <param name="phase">Short label for the log line, e.g. <c>before test run</c>.</param>
        /// <returns>Number of flags cleared, or -1 if the internal API is unavailable.</returns>
        public static int ClearForTests(string phase)
        {
            var cleared = ClearAll();
            if (cleared < 0)
                Debug.LogWarning(
                    "[SceneDirtiness] " + phase + ": could not clear dirty flags, so the Test Runner may ask to " +
                    "save the open scene(s). Do NOT accept that prompt on World_Gen.unity - see the " +
                    "'Running tests: never let Unity prompt to save the scene' section of AGENTS.md.");
            else
                Debug.Log("[SceneDirtiness] " + phase + ": cleared " + cleared +
                          " dirty scene flag(s) in memory; nothing saved, nothing unloaded.");
            return cleared;
        }
    }
}
#endif
