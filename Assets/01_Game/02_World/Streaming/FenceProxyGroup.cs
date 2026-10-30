using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World
{
    /// <summary>
    ///     One fence container's near/far state: the pieces it owns, the merged proxy that
    ///     stands in for them at distance, and the swap between the two.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         THE SWAP TOGGLES, IT DOES NOT INSTANTIATE. Pieces keep their GameObjects in both
    ///         states - only their <see cref="Renderer" />, <see cref="Collider" /> and
    ///         <see cref="MonoBehaviour" />s are enabled or disabled. That matters for two
    ///         measured reasons:
    ///     </para>
    ///     <list type="bullet">
    ///         <item>
    ///             <c>SetActive(false)</c> does not reduce LOAD cost - inactive objects are
    ///             still deserialised and constructed (handoff-fences.md section 5) - and
    ///             re-activating thousands of objects turns a cheap flag flip into a
    ///             hierarchy rebuild.
    ///         </item>
    ///         <item>
    ///             A disabled collider leaves the physics broadphase, which is where the real
    ///             per-frame cost of 51,510 BoxColliders lives. A disabled renderer leaves
    ///             culling and drawing. Neither needs the GameObject to be inactive.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         SCRIPTS ARE COLLECTED AS <see cref="MonoBehaviour" />, NOT AS A CONCRETE TYPE.
    ///         Two reasons: it names no type from the building assembly, so this file adds no
    ///         assembly reference; and it means "no scripts run on a far fence" stays true when
    ///         a script is added to the kit later, rather than silently doing nothing. On a
    ///         fence piece the MonoBehaviour set is exactly the gameplay scripts - MeshFilter
    ///         and the renderers are Components, not MonoBehaviours.
    ///     </para>
    /// </remarks>
    internal sealed class FenceProxyGroup
    {
        public Transform Root;
        public Renderer[] PieceRenderers;
        public Collider[] PieceColliders;
        public MonoBehaviour[] PieceScripts;
        public GameObject Proxy;

        /// <summary>
        ///     True when <see cref="Proxy" /> is an object the fence generator baked into the
        ///     scene, false when this component merged it at runtime. A baked proxy belongs to the
        ///     scene and must survive <c>ReleaseProxies</c>; a runtime one is ours to destroy.
        /// </summary>
        public bool ProxyIsBaked;

        /// <summary>World-space bounds of the REAL pieces, used for the distance test.</summary>
        public Bounds WorldBounds;

        /// <summary>
        ///     The manager that owns this group. Set when the group is registered, so a far/near swap can tell the
        ///     manager which colliders it disabled for LOD - the one fact the NavMesh blocker registry needs to
        ///     separate "disabled by distance" from "removed by a breach".
        /// </summary>
        public FenceProxyManager Owner;

        /// <summary>Whether the group is currently showing its proxy instead of its pieces.</summary>
        public bool IsFar { get; private set; }

        /// <summary>Renderers this group removes from the frame while far.</summary>
        public int PieceCount => PieceRenderers?.Length ?? 0;

        /// <summary>
        ///     Switches the group between its real pieces and the merged proxy. Idempotent, so
        ///     the manager can call it every tick with the state it wants.
        /// </summary>
        public void SetFar(bool far)
        {
            if (IsFar == far) return;
            IsFar = far;

            if (Proxy != null) Proxy.SetActive(far);

            SetRenderersEnabled(!far);
            SetScriptsEnabled(!far);
            SetCollidersEnabled(!far);

            // AFTER the collider flags: the manager's set must describe the state that is now true, because a
            // NavMesh bake may run in the same frame and asks it whether a disabled collider is a breach.
            if (Owner != null) Owner.ApplyColliderLodState(PieceColliders, far);
        }

        // Renderer, Collider and Behaviour each expose an `enabled` property but share no base
        // type that declares it - Renderer derives from Component, not Behaviour - so these are
        // three explicit loops rather than one generic. A `where T : Behaviour` constraint
        // silently rejects Renderer at compile time.
        private void SetRenderersEnabled(bool enabled)
        {
            if (PieceRenderers == null) return;
            for (var i = 0; i < PieceRenderers.Length; i++)
            {
                var renderer = PieceRenderers[i];
                if (renderer != null) renderer.enabled = enabled;
            }
        }

        private void SetScriptsEnabled(bool enabled)
        {
            if (PieceScripts == null) return;
            for (var i = 0; i < PieceScripts.Length; i++)
            {
                var script = PieceScripts[i];
                if (script != null) script.enabled = enabled;
            }
        }

        private void SetCollidersEnabled(bool enabled)
        {
            if (PieceColliders == null) return;
            for (var i = 0; i < PieceColliders.Length; i++)
            {
                var collider = PieceColliders[i];
                if (collider != null) collider.enabled = enabled;
            }
        }

        /// <summary>Builds the group's piece lists from the container's subtree.</summary>
        public static FenceProxyGroup Create(Transform container, List<Renderer> renderers,
            List<Collider> colliders, List<MonoBehaviour> scripts)
        {
            renderers.Clear();
            colliders.Clear();
            scripts.Clear();

            // ONE call on the container, NOT one per child.
            //
            // GetComponentsInChildren(includeInactive, List<T>) CLEARS the list before filling
            // it - it does not append. Looping the container's children and calling it per child
            // therefore leaves only the LAST child's components, which for a fence container is
            // one renderer. Measured: that reported pieces=11 for a scene holding 1,182, i.e. it
            // silently proxied one panel per lot and left the other 1,171 fully detailed.
            //
            // The container itself carries no renderer, so a single subtree call is exactly the
            // piece set and needs no filtering - EXCEPT for the merged proxy, which the city
            // pipeline now bakes into that same subtree. It is a child named FenceProxy holding
            // one renderer, one collider and no scripts; without the filter below it would come
            // back as a piece, and the group would merge the proxy into a proxy of itself.
            container.GetComponentsInChildren(true, renderers);
            container.GetComponentsInChildren(true, colliders);
            container.GetComponentsInChildren(true, scripts);

            var proxy = container.Find(FenceProxyNaming.ProxyObjectName);
            if (proxy != null)
            {
                RemoveUnder(renderers, proxy);
                RemoveUnder(colliders, proxy);
                RemoveUnder(scripts, proxy);
            }

            if (renderers.Count == 0) return null;

            return new FenceProxyGroup
            {
                Root = container,
                PieceRenderers = renderers.ToArray(),
                PieceColliders = colliders.ToArray(),
                PieceScripts = scripts.ToArray(),
                WorldBounds = ComputeBounds(renderers)
            };
        }

        private static Bounds ComputeBounds(List<Renderer> renderers)
        {
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Count; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        /// <summary>
        ///     Drops every element whose transform sits under <paramref name="root" />, in place
        ///     and without allocating - one write index, no LINQ, because this runs over a
        ///     container's whole subtree.
        /// </summary>
        private static void RemoveUnder<T>(List<T> items, Transform root) where T : Component
        {
            var write = 0;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                if (item.transform.IsChildOf(root)) continue;
                items[write++] = item;
            }

            if (write < items.Count) items.RemoveRange(write, items.Count - write);
        }
    }
}
