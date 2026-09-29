#if UNITY_EDITOR
// WorldWaterSystemEditorRepair.cs
// Runs the runtime water material repair in the EDITOR, so an opened or reloaded world scene is not pink.
//
// WHY THIS IS NEEDED AT ALL. WaterMaterialSet creates its materials at runtime with
// HideFlags.HideAndDontSave, which means they belong to the domain rather than to the scene. Every domain reload -
// and every scene close/reopen - destroys them, while the generated Ocean/Lake/River hosts ARE serialized and keep
// their now-dangling material reference. Unity then draws them with its error shader: flat magenta water.
//
// WHY IT COULD NOT BE FIXED WITH A MATERIAL ASSET. Making the water a saved .mat would serialize the reference and
// end the problem outright, but that is exactly what WaterMaterialSet exists to avoid - the look is a pure function
// of WorldWaterProfile, and baking it into an asset would put a second, silently stale copy of those settings in the
// project. The repair is therefore the right shape; it simply had no editor trigger. EnsureHostMaterials already
// exists, is idempotent, and leaves any renderer that HAS a material completely alone, so calling it from the editor
// restores exactly what a play session would have restored.
//
// The hook repairs the currently loaded scenes on every assembly reload and every scene open, which together cover
// both ways the materials are lost. In play mode the runtime Start()/RebuildRegistry hooks do this already, and the
// repair is a cheap no-op once the scene is healthy, so the overlap costs nothing.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.World.Ocean
{
    /// <summary>Editor-side trigger for the runtime water material repair.</summary>
    [InitializeOnLoad]
    internal static class WorldWaterSystemEditorRepair
    {
        static WorldWaterSystemEditorRepair()
        {
            EditorApplication.delayCall += RepairLoadedScenes;
            EditorSceneManager.sceneOpened += HandleSceneOpened;
        }

        private static void HandleSceneOpened(Scene scene, OpenSceneMode mode) => RepairLoadedScenes();

        /// <summary>
        ///     Re-binds the water material on every generated host in the loaded scenes that has lost it.
        /// </summary>
        /// <remarks>
        ///     Skipped during play: the runtime lifecycle already owns the repair there, and doing it from an editor
        ///     callback as well would only race it for no benefit.
        /// </remarks>
        private static void RepairLoadedScenes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var systems = Object.FindObjectsByType<WorldWaterSystem>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (var i = 0; i < systems.Length; i++)
            {
                var system = systems[i];
                if (system == null) continue;

                system.RepairHostMaterialsInEditor();
            }
        }
    }
}
#endif
