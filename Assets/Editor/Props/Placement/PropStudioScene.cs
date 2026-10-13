#if UNITY_EDITOR
// PropStudioScene.cs
// Owns the "Prop Studio" scene: the disposable workspace where a building prefab is staged so room
// furniture can be placed against it.
//
// WHY A SCENE AND NOT THE OPEN ONE: the active scene in this project is usually a generated world, and a
// staged building dropped into it sits among a million other objects - hard to find, hard to frame, and
// one stray Ctrl+S away from being written into a ~1.7 GB scene that must never be saved. A dedicated,
// tiny, persistent scene makes staging a known-good starting point every time.

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Ensures the Prop Studio scene exists and is the open scene, ready to stage into.</summary>
    public static class PropStudioScene
    {
        /// <summary>Where the studio scene lives. Beside the other tooling scenes, not with the game's.</summary>
        public const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";

        /// <summary>True when the studio scene is the one currently open.</summary>
        public static bool IsOpen =>
            SceneManager.GetActiveScene().path == ScenePath;

        /// <summary>
        ///     Opens the studio scene, creating and saving it first if it does not exist yet.
        /// </summary>
        /// <returns>True on success; false when the caller declined, or the scene could not be created.</returns>
        /// <remarks>
        ///     <para>
        ///     DIRTY SCENES ARE CLEARED IN MEMORY, NOT SAVED, and the caller is asked first. Switching scenes
        ///     with unsaved changes normally raises a save prompt, and in this project accepting that prompt
        ///     on <c>World_Gen.unity</c> writes a ~1.7 GB file that is entirely regenerated. So the flags are
        ///     cleared with <see cref="SceneDirtiness"/> — which touches no file — and the user is told that
        ///     is what happened rather than being asked a question whose safe answer is not obvious.
        ///     </para>
        ///     <para>
        ///     The studio is opened SINGLE, so the previous scene is unloaded. That is the point: the studio
        ///     is the workspace, and leaving the generated world loaded beside it would reintroduce exactly
        ///     the clutter it exists to remove.
        ///     </para>
        /// </remarks>
        public static bool EnsureOpen(out string message)
        {
            message = null;

            if (IsOpen)
                return true;

            if (!ConfirmDiscardOpenScenes(out message))
                return false;

            if (!File.Exists(ScenePath))
            {
                if (!CreateScene(out message))
                    return false;
            }

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                message = "Could not open " + ScenePath;
                return false;
            }

            message = "Opened " + ScenePath;
            return true;
        }

        /// <summary>
        ///     Asks before discarding unsaved changes, and clears the dirty flags in memory if allowed.
        /// </summary>
        /// <remarks>
        ///     A scene with NO unsaved changes is switched away from silently — there is nothing to lose and a
        ///     prompt would be noise. The dialog only appears when work would actually be affected.
        /// </remarks>
        private static bool ConfirmDiscardOpenScenes(out string message)
        {
            message = null;

            var dirty = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    dirty++;

            if (dirty == 0)
                return true;

            var proceed = EditorUtility.DisplayDialog(
                "Switch to Prop Studio?",
                $"{dirty} open scene(s) have unsaved changes.\n\n" +
                "Prop Studio is a separate scene, so switching to it unloads them. Their unsaved changes " +
                "will be DISCARDED — nothing is written to disk.\n\n" +
                "This is the safe answer for a generated world: World_Gen.unity is ~1.7 GB and fully " +
                "regenerated, so saving it is never what you want.",
                "Discard and switch", "Cancel");

            if (!proceed)
            {
                message = "Cancelled: the open scene(s) have unsaved changes.";
                return false;
            }

            var cleared = SceneDirtiness.ClearAll();
            Debug.Log($"[PropStudio] Cleared {cleared} dirty scene flag(s) in memory before switching. " +
                      "Nothing was saved.");
            return true;
        }

        /// <summary>Creates the studio scene on disk as an empty scene.</summary>
        /// <remarks>
        ///     EMPTY, with no default camera or light. A default light would silently change how staged props
        ///     read, and the tool's job is to show the props, not a lighting rig someone forgot was there.
        ///     The scene is also NOT added to the build settings: it is a workbench, and shipping it would
        ///     put an empty scene in the player.
        /// </remarks>
        private static bool CreateScene(out string message)
        {
            message = null;

            var folder = Path.GetDirectoryName(ScenePath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder))
            {
                message = "Folder does not exist: " + folder;
                return false;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                message = "Could not save the new scene to " + ScenePath;
                return false;
            }

            AssetDatabase.Refresh();
            Debug.Log("[PropStudio] Created " + ScenePath);
            return true;
        }
    }
}
#endif
