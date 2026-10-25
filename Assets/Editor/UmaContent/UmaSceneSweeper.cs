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
// The interruption sweep and the per-run sweep use the SAME name rules, through one predicate. A prefix list of `~Uma`
// and `Preview_` alone missed exactly the survivors this file's own documentation names - a `Dressed_<recipe>` body, the
// shared `InventoryIconRenderRig` and IconCapture's `~IconSubject` wrapper - so the menu item below reported "nothing to
// remove" over a scene that still held them.
//
// SweepNew - the per-run sweep - cannot use that rule alone, because UMA reparents a generated avatar out of its
// temporary root and the survivor is named after the recipe (`Dressed_<recipe>`) or lives under the shared
// `InventoryIconRenderRig`. It therefore records the root set before the run and removes only a root that is BOTH new
// AND named as pipeline output. A root it cannot name as its own is LEFT ALONE and reported, because a sweep can only
// damage a scene by removing something it merely failed to recognise.
using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Destroys temporary roots left in the open scene by interrupted UMA jobs.</summary>
    public static class UmaSceneSweeper
    {
        // `~Icon` is IconCapture's subject wrapper (`~IconSubject`) - the one temporary root that does not carry the
        // `~Uma` prefix, and the reason a prefix list of `~Uma`/`Preview_` swept nothing it was documented to sweep.
        private static readonly string[] Prefixes = { "~Uma", "~Icon", "Preview_" };

        /// <summary>
        ///     Root names the pipeline generates that do NOT carry a temporary prefix. `Dressed_` is a generated avatar
        ///     that UMA reparents out of its temporary root, so it survives there under its recipe-derived name.
        /// </summary>
        private static readonly string[] GeneratedPrefixes = { "Dressed_" };

        /// <summary>The shared icon-render rig root built by the icon capture stage; a run that created it removes it.</summary>
        private const string IconRigRootName = "InventoryIconRenderRig";

        /// <summary>Cap on names quoted in the "not provably ours" report, so a busy scene cannot flood the console.</summary>
        private const int MaxReportedNames = 8;

        // The array Capture() last handed out, and the scene it described. SweepNew refuses to act when its argument is
        // not that array, or when the active scene is no longer that scene - see SweepNew.
        private static GameObject[] _snapshotRoots;
        private static Scene _snapshotScene;
        private static bool _snapshotSceneValid;

        // Whether that scene was ALREADY dirty when captured, so SweepNew can put the flag back where the run found it.
        private static bool _snapshotSceneWasDirty;

        /// <summary>
        ///     Destroys every root object the pipeline can have named. Returns how many were removed; anything above
        ///     zero means a previous job was interrupted, so it is logged as a warning rather than quietly tidied.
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
                if (root == null || !IsPipelineRoot(root.name)) continue;

                UnityEngine.Object.DestroyImmediate(root);
                removed++;
            }

            if (removed > 0)
                Debug.LogWarning("[UmaSceneSweeper] removed " + removed +
                                 " leftover pipeline object(s) from '" + scene.name +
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
        ///     The scene's current root set, for <see cref="SweepNew" />, plus the scene it came from.
        ///     <para>
        ///     NAME PREFIXES ARE NOT ENOUGH, which is what the first version of this class got wrong: the body that
        ///     BuildFittedSlot leaves behind is called `Dressed_FittedSlot`, not `~UmaFittedSlot`, because the temporary
        ///     root is destroyed while its generated CHILD survives - something in UMA's slot processing reparents it. The
        ///     same is true of IconCapture's `~IconSubject`, which is a child of a rig rather than a root.
        ///     </para>
        ///     <para>
        ///     The snapshot and the active scene are paired so <see cref="SweepNew" /> can tell "this run added a root"
        ///     from "the active scene is not the one this snapshot describes". A snapshot taken while no scene was open
        ///     is recorded as unusable, never as an empty root set, so it cannot make the next scene look entirely new.
        ///     </para>
        /// </summary>
        public static GameObject[] Capture()
        {
            var scene = SceneManager.GetActiveScene();
            _snapshotScene = scene;
            _snapshotSceneValid = scene.IsValid();
            _snapshotSceneWasDirty = _snapshotSceneValid && scene.isDirty;

            _snapshotRoots = _snapshotSceneValid ? scene.GetRootGameObjects() : Array.Empty<GameObject>();
            return _snapshotRoots;
        }

        /// <summary>
        ///     Destroys every ROOT that was not present when <paramref name="before" /> was captured AND that is named
        ///     as pipeline output, plus any pipeline-named child of an icon rig it keeps. Roots it cannot prove it
        ///     created are left in place and reported.
        ///     <para>
        ///     A SNAPSHOT ONLY DESCRIBES THE SCENE IT WAS TAKEN IN. If the active scene has changed - the sweeper's
        ///     own callers run inside a job that may open one, and `Capture` re-reads whatever is active - every root
        ///     of the new scene would look "new". That case is a REFUSAL, not a wipe: nothing is destroyed and a
        ///     warning names both scenes, so a scene switch can never cost the user their scene.
        ///     </para>
        /// </summary>
        public static int SweepNew(GameObject[] before)
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || before == null) return 0;

            if (!SnapshotApplies(before, scene))
            {
                Debug.LogWarning("[UmaSceneSweeper] REFUSED to sweep '" + scene.name + "': the snapshot was not taken " +
                                 "by Capture() for this scene (it describes '" + Describe(_snapshotScene) + "'), so " +
                                 "every root here would look new. Nothing was destroyed.");
                return 0;
            }

            var roots = scene.GetRootGameObjects();
            var removed = 0;
            var kept = 0;
            var keptNames = new StringBuilder();

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root == null) continue;

                if (WasThere(root, before))
                {
                    // THE RIG WAS ALREADY HERE, so it stays - but the icon stage REPARENTS its subject avatar into it,
                    // which makes that leftover a CHILD of the rig and invisible to a root loop. Only pipeline names
                    // are matched, so a preview instance someone parked under the rig is left alone.
                    if (IsIconRig(root.name)) removed += SweepTemporaryChildren(root.transform);
                    continue;
                }

                if (!IsPipelineRoot(root.name))
                {
                    // NOT PROVABLY OURS: it may be the user's, another tool's, or from a scene this snapshot does not
                    // describe. Leaving it is the only safe answer, and saying so keeps the leftover visible.
                    kept++;
                    if (kept <= MaxReportedNames) AppendName(keptNames, root.name);
                    continue;
                }

                UnityEngine.Object.DestroyImmediate(root);
                removed++;
            }

            if (removed > 0)
                Debug.Log("[UmaSceneSweeper] removed " + removed + " pipeline-created object(s) in '" + scene.name +
                          "'.");

            if (kept > 0)
                Debug.LogWarning("[UmaSceneSweeper] LEFT " + kept + " root object(s) in '" + scene.name +
                                 "' that this run cannot prove it created: " + keptNames.ToString() +
                                 (kept > MaxReportedNames ? ", ..." : string.Empty) + ". They were not destroyed.");

            // A RUN THAT RESTORES THE ROOT SET STILL LEAVES THE SCENE DIRTY: DestroyImmediate sets the flag, and so do
            // the stages themselves (the icon rig marks the scene dirty as it is built). Saving to get back to clean is
            // not allowed here - the world scenes are ~1.7 GB and fully regenerated - so the flag is restored in memory.
            RestoreDirtiness(scene);

            return removed;
        }

        /// <summary>
        ///     Puts the dirty flag back where the run found it, in memory. Only a scene that was CLEAN before the run is
        ///     cleared: if it was already dirty, that dirtiness is the user's unsaved work and clearing it would hide
        ///     their changes.
        /// </summary>
        private static void RestoreDirtiness(Scene scene)
        {
            if (_snapshotSceneWasDirty || !scene.isDirty) return;

            // SceneDirtiness.ClearAll is the only in-memory lever this project has, and it clears EVERY loaded scene -
            // so it is used only when this scene is the only dirty one. Otherwise the flag stays, which is the honest
            // outcome: the run did leave this scene dirty.
            if (!IsOnlyDirtyScene(scene)) return;

            var cleared = SceneDirtiness.ClearAll();
            if (cleared > 0)
                Debug.Log("[UmaSceneSweeper] cleared " + cleared + " dirty scene flag(s) in memory after sweeping '" +
                          scene.name + "'; it was clean before the run, nothing was saved.");
        }

        private static bool IsOnlyDirtyScene(Scene scene)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var other = SceneManager.GetSceneAt(i);
                if (other != scene && other.isLoaded && other.isDirty) return false;
            }

            return true;
        }

        /// <summary>
        ///     Destroys pipeline-named CHILDREN of an object the sweep is keeping. The icon stage reparents its
        ///     `~IconSubject` avatar into the shared rig, so it is never a root - without this, one survives every run
        ///     until the next capture happens to clear the rig's preview root.
        /// </summary>
        private static int SweepTemporaryChildren(Transform parent)
        {
            var removed = 0;
            var children = parent.GetComponentsInChildren<Transform>(true);

            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                if (child == null || !IsTemporary(child.name)) continue;

                UnityEngine.Object.DestroyImmediate(child.gameObject);
                removed++;
            }

            return removed;
        }

        /// <summary>
        ///     True only when <paramref name="before" /> is the snapshot this class handed out and it still describes
        ///     <paramref name="scene" />. Refusing otherwise is what stops a scene switch - or a capture taken while no
        ///     scene was open - from turning the whole scene into "new" roots.
        /// </summary>
        private static bool SnapshotApplies(GameObject[] before, Scene scene)
        {
            if (!ReferenceEquals(before, _snapshotRoots)) return false;
            if (!_snapshotSceneValid || _snapshotScene.handle != scene.handle) return false;

            // A snapshot whose roots are ALL destroyed describes a scene that no longer exists (a Single-mode reload
            // can leave the handle looking unchanged). Unusable, not "everything is new".
            if (before.Length == 0) return true;

            for (var i = 0; i < before.Length; i++)
                if (before[i] != null)
                    return true;

            return false;
        }

        private static string Describe(Scene scene) =>
            scene.IsValid() ? scene.name + "#" + scene.handle : "<invalid>";

        private static void AppendName(StringBuilder into, string name)
        {
            if (into.Length > 0) into.Append(", ");
            into.Append('\'').Append(name).Append('\'');
        }

        /// <summary>
        ///     True when the pipeline provably owns a root with this name. Deliberately conservative: a name it does not
        ///     recognise makes <see cref="SweepNew" /> leave the root alone.
        /// </summary>
        private static bool IsPipelineRoot(string name)
        {
            if (IsTemporary(name)) return true;
            if (string.IsNullOrEmpty(name)) return false;

            if (IsIconRig(name)) return true;

            for (var i = 0; i < GeneratedPrefixes.Length; i++)
                if (name.StartsWith(GeneratedPrefixes[i], StringComparison.Ordinal))
                    return true;

            return false;
        }

        private static bool IsIconRig(string name) => string.Equals(name, IconRigRootName, StringComparison.Ordinal);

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
