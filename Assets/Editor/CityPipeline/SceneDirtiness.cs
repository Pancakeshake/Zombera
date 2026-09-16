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
    }
}
#endif
