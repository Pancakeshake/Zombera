#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Collapses a generated building in the Scene Hierarchy when its prefab is opened.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Unity's Hierarchy expansion is per-GameObject editor state, so a tree arrives expanded and a
    ///     generated building lands as a wall of open rows (Floors, Ceilings and Walls all unfolded).
    ///     </para>
    ///     <para>
    ///     <b>Collapsing the object the generator just built does not fix that.</b> That object is a
    ///     temporary used to author the prefab and is destroyed moments later, while the tree you look at
    ///     is the prefab opened in Prefab Mode — a different object graph with different instance IDs.
    ///     So the collapse has to run on the stage's root, which means hooking
    ///     <see cref="PrefabStage.prefabStageOpened" /> rather than doing it at generation time.
    ///     </para>
    ///     <para>
    ///     Every step degrades to doing nothing rather than throwing: this is presentation, and a
    ///     generator run must never fail over an unfolded tree.
    ///     </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class GeneratedHierarchyCollapse
    {
        /// <summary>
        ///     How many editor ticks to keep re-collapsing after a stage opens. One shot is not enough:
        ///     the hierarchy populates its rows over the next few frames and re-expands as it goes, so a
        ///     single delay call lands before the tree it is meant to fold.
        /// </summary>
        private const int CollapsePasses = 8;

        private static Type s_windowType;
        private static MethodInfo s_setExpanded;

        private static GameObject s_target;
        private static int s_passesLeft;

        static GeneratedHierarchyCollapse()
        {
            PrefabStage.prefabStageOpened += OnPrefabStageOpened;
            EditorApplication.update += Tick;

            // Also handle a stage that is already open when scripts reload.
            EditorApplication.delayCall += CollapseCurrentStage;
        }

        private static void OnPrefabStageOpened(PrefabStage stage)
        {
            if (stage?.prefabContentsRoot == null)
                return;

            s_target = stage.prefabContentsRoot;
            s_passesLeft = CollapsePasses;
        }

        private static void CollapseCurrentStage()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage?.prefabContentsRoot == null)
                return;

            s_target = stage.prefabContentsRoot;
            s_passesLeft = CollapsePasses;
        }

        /// <summary>
        ///     Re-applies the collapse for a few frames after a stage opens, then unsubscribes itself by
        ///     running out of passes. Idle cost is one integer test per editor update.
        /// </summary>
        private static void Tick()
        {
            if (s_passesLeft <= 0)
                return;

            s_passesLeft--;

            if (s_target == null)
            {
                s_passesLeft = 0;
                return;
            }

            Collapse(s_target);

            if (s_passesLeft == 0)
                s_target = null;
        }

        /// <summary>Collapses <paramref name="root" /> and everything under it in the Hierarchy window.</summary>
        internal static void Collapse(GameObject root)
        {
            if (root == null || !ResolveWindowApi())
                return;

            // The Hierarchy window is one instance; in Prefab Mode it shows the stage's tree.
            var window = EditorWindow.GetWindow(s_windowType, false, null, false);
            if (window == null)
                return;

            s_setExpanded.Invoke(window, new object[] { root.GetInstanceID(), false });
            window.Repaint();
        }

        /// <summary>Reports whether the collapse can run, for callers that want to check it.</summary>
        internal static bool IsAvailable() => ResolveWindowApi();

        private static bool ResolveWindowApi()
        {
            if (s_setExpanded != null)
                return true;

            // SceneHierarchyWindow is internal; SetExpandedRecursive is the call PrefabUtility uses.
            s_windowType = typeof(EditorWindow).Assembly.GetType("UnityEditor.SceneHierarchyWindow");
            if (s_windowType == null)
                return false;

            s_setExpanded = s_windowType.GetMethod("SetExpandedRecursive",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            return s_setExpanded != null;
        }
    }
}
#endif
