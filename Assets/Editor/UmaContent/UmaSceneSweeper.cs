#if UNITY_EDITOR
// UmaSceneSweeper.cs
// Removes the temporary hierarchies UMA jobs leave behind when they are interrupted.
//
// WHY THIS IS NEEDED. Every job that has to build a character creates a hidden root - ~UmaWornPreview, ~UmaContentVerify,
// ~UmaFittedSlot, ~UmaIconCapture - and destroys it in a `finally`. That is correct while the job runs to completion, and
// it is not enough: a job that is interrupted (an aborted CLI call, a cancelled queue entry, a domain reload mid-run)
// never reaches its `finally`, and the avatar it had just generated stays in the scene as a real, visible, fully
// generated body. Nothing ever removed them, so the open scene accumulated one per interruption - two stacked bodies in
// Clothes Fitting, which is exactly what a user asking "do we just keep adding bodies?" is looking at.
//
// They are not merely untidy. UMA generation is driven through a single UMAGeneratorBuiltin, and a stale avatar in the
// scene takes part in it; an earlier worn-preview render came back with FOUR bodies in one frame because leftovers from a
// probe script were being drawn alongside the two the job had built.
//
// Sweeping is done by NAME PREFIX at scene root, so it can never delete a real scene object: the prefixes below are only
// ever used by temporary job roots.
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Destroys temporary roots left in the open scene by interrupted UMA jobs.</summary>
    public static class UmaSceneSweeper
    {
        private static readonly string[] Prefixes = { "~Uma", "Preview_" };

        /// <summary>
        ///     Destroys every root object whose name starts with a temporary prefix. Returns how many were removed;
        ///     anything above zero means a previous job was interrupted, so it is logged as a warning rather than quietly
        ///     tidied.
        /// </summary>
        public static int Sweep()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return 0;

            var roots = scene.GetRootGameObjects();
            var removed = 0;

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root == null || !IsTemporary(root.name)) continue;

                UnityEngine.Object.DestroyImmediate(root);
                removed++;
            }

            if (removed > 0)
                Debug.LogWarning("[UmaSceneSweeper] removed " + removed +
                                 " leftover temporary object(s) from '" + scene.name +
                                 "'. A previous job was interrupted before its cleanup ran.");

            return removed;
        }

        /// <summary>Console-callable form, so the sweep does not need a code change to run.</summary>
        [MenuItem("Tools/Items/UMA/Sweep Leftover Preview Objects")]
        public static void MenuSweep()
        {
            var removed = Sweep();
            if (removed == 0) Debug.Log("[UmaSceneSweeper] nothing to remove.");
        }

        /// <summary>
        ///     The scene's current root set, for <see cref="SweepNew" />.
        ///     <para>
        ///     NAME PREFIXES ARE NOT ENOUGH, which is what the first version of this class got wrong: the body that
        ///     BuildFittedSlot leaves behind is called `Dressed_FittedSlot`, not `~UmaFittedSlot`, because the temporary
        ///     root is destroyed while its generated CHILD survives - something in UMA's slot processing reparents it. The
        ///     same is true of IconCapture's `~IconSubject`, which is a child of a rig rather than a root. A snapshot of the
        ///     root set does not need to know any of that: whatever a run adds, it removes, so a pipeline run leaves the
        ///     scene exactly as it found it.
        ///     </para>
        /// </summary>
        public static GameObject[] Capture()
        {
            var scene = SceneManager.GetActiveScene();
            return scene.IsValid() ? scene.GetRootGameObjects() : Array.Empty<GameObject>();
        }

        /// <summary>Destroys every ROOT that was not present when <paramref name="before" /> was captured.</summary>
        public static int SweepNew(GameObject[] before)
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || before == null) return 0;

            var roots = scene.GetRootGameObjects();
            var removed = 0;

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root == null || WasThere(root, before)) continue;

                UnityEngine.Object.DestroyImmediate(root);
                removed++;
            }

            if (removed > 0)
                Debug.Log("[UmaSceneSweeper] removed " + removed + " object(s) this run created in '" + scene.name + "'.");

            return removed;
        }

        private static bool WasThere(GameObject root, GameObject[] before)
        {
            for (var i = 0; i < before.Length; i++)
                if (ReferenceEquals(before[i], root))
                    return true;

            return false;
        }

        private static bool IsTemporary(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            for (var i = 0; i < Prefixes.Length; i++)
                if (name.StartsWith(Prefixes[i], StringComparison.Ordinal))
                    return true;

            return false;
        }
    }
}
#endif
