#if UNITY_EDITOR
// EditorOnlySceneStripper.cs
// Removes editor-only components from scenes AS THEY ARE BUILT, without editing the scene assets.
//
// WHY THIS EXISTS. World.unity is a ~1.78 GB BINARY scene, and it carries an
// EditorAssembledBuildingArchetypeResolver component. That class is genuine editor tooling - it reads the assembled
// building catalog through AssetDatabase - and its whole file is wrapped in #if UNITY_EDITOR. A player therefore has no
// such class, and Unity reports the baked component as:
//
//     A scripted object (probably ...EditorAssembledBuildingArchetypeResolver?) has a different serialization layout
//     when loading. (Read 32 bytes but expected 72 bytes)
//
// twice, every run. That error is also what raises the on-screen development-build console, so it is worth removing
// rather than tolerating.
//
// WHY NOT JUST CLEAN THE SCENE. The alternatives are to load and re-save a 1.78 GB binary scene (slow, and a scene
// save is the operation this project has repeatedly been burned by), or to make the class compile in a player - which
// it cannot, because the catalog load it performs is editor-only by necessity. Stripping at build time leaves the
// scene asset exactly as the editor needs it and makes the shipped build clean, every build, with no manual step.
//
// THE MATCH IS BY TYPE NAME, deliberately. Type identity is not available for a class that only exists in one
// compilation, and matching on the name also keeps this file free of an assembly reference to the tool it removes.

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor.Build
{
    /// <summary>Strips known editor-only components from each scene during a build.</summary>
    public sealed class EditorOnlySceneStripper : IProcessSceneWithReport
    {
        /// <summary>
        ///     Fully qualified names of components that must never reach a player, because their type does not exist
        ///     there. Add an entry rather than tolerating a build-time warning.
        /// </summary>
        private static readonly string[] EditorOnlyComponentTypeNames =
        {
            "Zombera.World.CityPipeline.WorldBuilder.Views.EditorAssembledBuildingArchetypeResolver"
        };

        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // Build-only. The same callback is raised while the editor enters play mode, and there the editor resolver
            // is the one that actually works - stripping it would break the editor path to fix the player path.
            if (!BuildPipeline.isBuildingPlayer) return;

            var roots = scene.GetRootGameObjects();
            var stripped = 0;

            for (var r = 0; r < roots.Length; r++)
            {
                var behaviours = roots[r].GetComponentsInChildren<MonoBehaviour>(true);
                for (var b = 0; b < behaviours.Length; b++)
                {
                    var behaviour = behaviours[b];
                    if (behaviour == null || !IsEditorOnly(behaviour.GetType())) continue;

                    Object.DestroyImmediate(behaviour);
                    stripped++;
                }
            }

            if (stripped > 0)
            {
                Debug.Log("[EditorOnlySceneStripper] Removed " + stripped + " editor-only component(s) from scene '" +
                          scene.name + "' before building it.");
            }
        }

        private static bool IsEditorOnly(System.Type type)
        {
            var fullName = type.FullName;
            for (var i = 0; i < EditorOnlyComponentTypeNames.Length; i++)
            {
                if (fullName == EditorOnlyComponentTypeNames[i]) return true;
            }

            return false;
        }
    }
}
#endif
