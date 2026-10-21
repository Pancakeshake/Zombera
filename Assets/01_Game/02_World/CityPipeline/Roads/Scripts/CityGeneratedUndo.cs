#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
#endif
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Undo registration for bulk city content placement: the CONTAINER is registered once and the
    ///     objects placed inside it are not registered at all.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. A content step places thousands of objects and the pipeline runner
    ///         collapses the whole step into ONE undo group, so a per-object
    ///         <c>Undo.RegisterCreatedObjectUndo</c> puts one record per placed object into that group.
    ///         Past Unity's limit the editor starts logging, as an <b>error</b>:
    ///         <c>Action caused undo stack overflow. Some undo information may have been lost.</c>
    ///         Measured in this project on 2026-10-16: 66 of those errors in a single session, each one
    ///         logged from the frame in which the group crossed the limit - so the stack names
    ///         <c>CityDistrictLotPlacement.CommitPlacedBuilding</c>,
    ///         <c>CityPrefabResidentialLotBuilder.CreateFenceContainer</c>,
    ///         <c>CityParkedCarPlacer</c> and <c>CityStreetSignPlacer</c>, which is where the count ran
    ///         out rather than where the records came from.
    ///     </para>
    ///     <para>
    ///         THE FIX. Register the container once (<see cref="RegisterRoot" />) and create its children
    ///         with <see cref="RegisterChild" />. ONE record still undoes the entire area, because undoing
    ///         a created GameObject destroys its children with it - so the undo granularity the user sees
    ///         (one Ctrl+Z per container) is unchanged, and only the record count collapses. An object
    ///         with no registered ancestor still gets its own record, so nothing that was undoable before
    ///         becomes un-undoable.
    ///     </para>
    ///     <para>
    ///         Only the roots are remembered, never the placed objects, and destroyed roots are dropped on
    ///         every use - a stale entry can therefore never keep a live object covered.
    ///     </para>
    /// </remarks>
    internal static class CityGeneratedUndo
    {
        /// <summary>Containers registered as created, whose subtrees need no further records.</summary>
#if UNITY_EDITOR
        private static readonly List<Transform> Roots = new();
        private static int _recordsMade;
        private static int _recordsSkipped;
        private static int _recordsSuppressed;
#endif

        /// <summary>
        ///     When true, NOTHING is registered and the editor's undo stack is left alone. Set for a
        ///     pipeline run, where the run's own Reset stage owns restoring the world - and where a single
        ///     undo step could not restore a coherent world anyway, because 47 stages each collapse their
        ///     own group.
        /// </summary>
        /// <remarks>
        ///     This is what makes a full content pass fit inside the undo budget at all. A record for a
        ///     container is serialized WITH the children it owns, so even one record per container is
        ///     megabytes once the buildings are inside it: measured on a 4,497-building city, one record per
        ///     container still crossed Unity's cap twice, and suppressing the clears on top of that left it
        ///     crossing once. Manual (inspector) runs keep full undo - they set this false.
        /// </remarks>
        internal static bool SuppressRecords { get; set; }

        /// <summary>Records actually pushed to Unity's undo stack since the last <see cref="ResetCounters" />.</summary>
        internal static int RecordsMade
        {
#if UNITY_EDITOR
            get => _recordsMade;
#else
            get => 0;
#endif
        }

        /// <summary>Per-object records avoided because a registered container already covers them.</summary>
        internal static int RecordsSkipped
        {
#if UNITY_EDITOR
            get => _recordsSkipped;
#else
            get => 0;
#endif
        }

        /// <summary>Records avoided because <see cref="SuppressRecords" /> was set.</summary>
        internal static int RecordsSuppressed
        {
#if UNITY_EDITOR
            get => _recordsSuppressed;
#else
            get => 0;
#endif
        }

        /// <summary>Zeroes the counters so one pipeline step can report its own numbers.</summary>
        internal static void ResetCounters()
        {
#if UNITY_EDITOR
            _recordsMade = 0;
            _recordsSkipped = 0;
            _recordsSuppressed = 0;
#endif
        }

        /// <summary>
        ///     Registers a freshly created container as the undo root of everything that will be placed
        ///     under it. ONLY call this for an object this pass just created - undoing a registered root
        ///     destroys it, so a pre-existing container would be deleted by Ctrl+Z.
        /// </summary>
        internal static void RegisterRoot(Object root, string label)
        {
#if UNITY_EDITOR
            if (root == null)
                return;

            if (SuppressRecords)
            {
                _recordsSuppressed++;
                return;
            }

            Undo.RegisterCreatedObjectUndo(root, label);
            _recordsMade++;

            var rootTransform = ResolveTransform(root);
            if (rootTransform == null)
                return;

            PruneDestroyedRoots();
            if (!Roots.Contains(rootTransform))
                Roots.Add(rootTransform);
#endif
        }

        /// <summary>
        ///     Registers a placed object, unless a container registered by <see cref="RegisterRoot" /> is
        ///     already its ancestor - in which case that container's single record covers it.
        /// </summary>
        internal static void RegisterChild(Object placed, string label)
        {
#if UNITY_EDITOR
            if (placed == null)
                return;

            if (SuppressRecords)
            {
                _recordsSuppressed++;
                return;
            }

            var transform = ResolveTransform(placed);
            if (transform != null && HasRegisteredAncestor(transform))
            {
                _recordsSkipped++;
                return;
            }

            Undo.RegisterCreatedObjectUndo(placed, label);
            _recordsMade++;
#endif
        }

        /// <summary>
        ///     Destroys an object this pass created and then rejected. A covered object needs no record:
        ///     undoing its container removes the container and everything still under it, and a rejected
        ///     candidate is not something the user can undo back into existence meaningfully.
        /// </summary>
        internal static void DestroyGenerated(Object generated)
        {
            if (generated == null)
                return;

#if UNITY_EDITOR
            if (SuppressRecords)
            {
                Object.DestroyImmediate(generated);
                return;
            }

            var transform = ResolveTransform(generated);
            if (transform != null && HasRegisteredAncestor(transform))
            {
                ForgetRegisteredRoot(transform);
                Object.DestroyImmediate(generated);
                return;
            }

            Undo.DestroyObjectImmediate(generated);
#else
            Object.Destroy(generated);
#endif
        }

#if UNITY_EDITOR
        /// <summary>One log line per pass, so a regression shows up as a number rather than as error spam.</summary>
        internal static string DescribeCounters() =>
            "undoRecords=" + _recordsMade + " skipped=" + _recordsSkipped +
            (_recordsSuppressed > 0 ? " suppressed=" + _recordsSuppressed : string.Empty);

        private static Transform ResolveTransform(Object obj)
        {
            switch (obj)
            {
                case Transform transform:
                    return transform;
                case GameObject gameObject:
                    return gameObject.transform;
                case Component component:
                    return component.transform;
                default:
                    return null;
            }
        }

        private static bool HasRegisteredAncestor(Transform transform)
        {
            if (Roots.Count == 0)
                return false;

            PruneDestroyedRoots();
            for (var current = transform; current != null; current = current.parent)
                for (var i = 0; i < Roots.Count; i++)
                    if (Roots[i] == current)
                        return true;

            return false;
        }

        private static void PruneDestroyedRoots()
        {
            for (var i = Roots.Count - 1; i >= 0; i--)
                if (Roots[i] == null)
                    Roots.RemoveAt(i);
        }

        /// <summary>
        ///     Drops <paramref name="transform" /> from the root list when it is itself a registered root -
        ///     a pass that registers a container and then discards it empty must not leave it covering the
        ///     remaining work.
        /// </summary>
        private static void ForgetRegisteredRoot(Transform transform)
        {
            for (var i = Roots.Count - 1; i >= 0; i--)
                if (Roots[i] == transform)
                    Roots.RemoveAt(i);
        }
#endif
    }
}
