#if UNITY_EDITOR
// StreamedCityProxyGeometryHelper.ShellBlocker.cs
// WHY A BUILDING'S BAKE SHAPE IS ITS SHELL AND NOT A BOX. Split out of StreamedCityProxyGeometryHelper.cs so
// each file stays under the 500-line rule (AGENTS.md section 2).
//
// WHAT WAS WRONG. A placed building's only collider was one BoxCollider over the whole footprint, on layer 0.
// The NavMesh bake collects blockers by LAYER (StreamingNavMeshTileService.NavMeshBlockerLayer = 7), so no part
// of any building was ever in the NavMesh - measured: 4,506 building colliders, 0 on the blocker layer - and
// every unit walked through every wall. That is the same defect fences had, one layer down.
//
// WHY NOT JUST PUT THE BOX ON LAYER 7. A box has no doorway by construction, so baking it walls the building up
// solid: nothing walks through a wall and nothing walks in either. The shell mesh carries whatever openings the
// model has, and is what the player already sees.
//
// WHY THE COLLIDER'S OWN GAMEOBJECT CARRIES NO MeshFilter, AND WHY THAT IS LOAD-BEARING.
// StreamingNavMeshTileService.TryBuildBlockerSource reads a MeshFilter BEFORE it reads the collider, and uses
// whatever mesh it finds. Attaching this collider to the shell renderer's GameObject - the obvious place - would
// therefore bake that renderer's mesh and leave the collider as pure decoration, and the two would silently
// agree until someone changed one of them. A bare child with only a MeshCollider has exactly one answer.
//
// WHAT REPLACED WHAT. The footprint box is REMOVED, not kept alongside. It blocked the player from a building
// they can walk into through the door, and it was the shape the bake would have taken had it ever been on the
// right layer. The shell is now the building's collision AND its navigation shape, which is the same statement
// made once instead of twice.

using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    internal sealed partial class StreamedCityProxyGeometryHelper
    {
        /// <summary>Name of the child that carries the shell collider. Named for the probe that reads it.</summary>
        internal const string ShellBlockerChildName = "ProxyShellBlocker";

        /// <summary>Name of the shell renderer child, as <c>SpawnOutputs</c> creates it.</summary>
        private const string ShellRendererName = "ProxyMesh_Shell";

        /// <summary>
        ///     Makes the proxy's COLLISION and its NAVIGATION SHAPE the same thing: a MeshCollider on the merged
        ///     shell mesh, on the NavMesh blocker layer.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         Returns false when there is no shell renderer to take a mesh from, which is a proxy that was
        ///         collapsed without the shell/interior split. The caller decides whether that is fatal; a proxy
        ///         with no blocker is the state this method exists to end, so it is reported rather than ignored.
        ///     </para>
        ///     <para>
        ///         IDEMPOTENT. Re-running the bake with an existing <see cref="ShellBlockerChildName" /> child
        ///         replaces it instead of adding a second collider - a prefab with two identical MeshColliders
        ///         would be baked twice per tile, and the duplicate would be invisible in the inspector.
        ///     </para>
        /// </remarks>
        internal bool EnsureProxyShellBlocker(GameObject proxyRoot, out string failureReason)
        {
            failureReason = string.Empty;
            if (proxyRoot == null)
            {
                failureReason = "Proxy root is null.";
                return false;
            }

            RemoveExistingShellBlocker(proxyRoot.transform);

            // A baked plan gives real doorways; without one, keep today's shell-mesh blocker.
            if (TryEnsurePlanBlocker(proxyRoot)) return true;

            var shellMesh = ResolveShellMesh(proxyRoot.transform);
            if (shellMesh == null)
            {
                failureReason = "No shell renderer with a mesh was found, so the proxy has no bake shape. " +
                                "Expected a '" + ShellRendererName + "' child from TryCollapseMeshRenderersSplit.";
                return false;
            }

            var blocker = new GameObject(ShellBlockerChildName);
            blocker.transform.SetParent(proxyRoot.transform, false);

            // The LAYER is what the bake collects on, and it is read from the collider's own GameObject - the
            // prefab root's layer is irrelevant to it.
            blocker.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;

            var collider = blocker.AddComponent<MeshCollider>();
            collider.sharedMesh = shellMesh;
            collider.convex = false;
            collider.isTrigger = false;
            collider.enabled = true;

            return true;
        }

        /// <summary>
        ///     The mesh a blocker may take: the SHELL bucket's, never the interior's.
        /// </summary>
        /// <remarks>
        ///     The interior is floors and partitions. Baking it would wall off the inside of every building, which
        ///     is the opposite of the fix - and it is a separate renderer precisely so the two can be told apart.
        /// </remarks>
        private static Mesh ResolveShellMesh(Transform proxyRoot)
        {
            var filter = proxyRoot.Find(ShellRendererName);
            if (filter != null)
            {
                var shellFilter = filter.GetComponent<MeshFilter>();
                if (shellFilter != null && shellFilter.sharedMesh != null)
                    return shellFilter.sharedMesh;
            }

            return null;
        }

        /// <summary>Removes a previously baked blocker child, so a re-bake cannot leave two colliders behind.</summary>
        private static void RemoveExistingShellBlocker(Transform proxyRoot)
        {
            var existing = proxyRoot.Find(ShellBlockerChildName);
            if (existing != null)
                Object.DestroyImmediate(existing.gameObject);
        }
    }
}
#endif
