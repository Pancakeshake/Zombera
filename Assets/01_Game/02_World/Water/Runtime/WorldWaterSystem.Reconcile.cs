using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Reconciliation, volume registration, teardown and the clear/reset entry points the pipeline calls.
    /// </summary>
    /// <remarks>
    ///     Every mutation of generated scene content goes through here, so there is exactly one place that decides what a
    ///     rebuild owns. That is what makes clear, reset and teardown idempotent: each one operates on the tracked body
    ///     list and the tracked root list, both of which are emptied as they are consumed, so a second call has nothing
    ///     left to do rather than destroying something twice.
    /// </remarks>
    public sealed partial class WorldWaterSystem
    {
        private readonly List<WaterBodyRuntime> _oceanBodies = new();
        private readonly List<WaterBodyRuntime> _lakeBodies = new();
        private readonly List<WaterBodyRuntime> _riverBodies = new();

        /// <summary>Set once when a host was created without a material, so the warning is not repeated per body.</summary>
        private static bool _warnedMissingMaterial;

        /// <summary>
        ///     Merges one kind's freshly generated bodies into what already exists, destroying the hosts that were
        ///     replaced or dropped.
        /// </summary>
        private void Reconcile(
            WaterBodyKind kind,
            List<WaterBodyRuntime> desired,
            List<GeneratedBody> generated)
        {
            var existing = ResolveBodyList(kind);
            _pendingDestroy.Clear();
            var result = WaterBodyReconciler.Reconcile(
                kind, existing, generated, _pendingDestroy, _reconcileScratch);

            _lastMetrics.createdBodies += result.Created;
            _lastMetrics.updatedBodies += result.Updated;
            _lastMetrics.unchangedBodies += result.Unchanged;
            _lastMetrics.removedBodies += result.Removed;

            DestroyPending();
            // A reconciled body list is authoritative for its kind, so the kind's body count is exactly its length.
            desired.Clear();
            desired.AddRange(existing);
        }

        private List<WaterBodyRuntime> ResolveBodyList(WaterBodyKind kind) =>
            kind switch
            {
                WaterBodyKind.Ocean => _oceanBodies,
                WaterBodyKind.Lake => _lakeBodies,
                _ => _riverBodies
            };

        /// <summary>
        ///     Destroys the hosts the reconciler retired.
        /// </summary>
        /// <remarks>
        ///     Hosts are destroyed with <c>DestroyImmediate</c> in edit mode and <c>Destroy</c> at runtime. The generated
        ///     mesh is destroyed alongside its host, because a <see cref="Mesh"/> created at runtime is not owned by
        ///     anything and would otherwise leak for the lifetime of the process - which on a world rebuild is a leak per
        ///     rebuild.
        /// </remarks>
        private void DestroyPending()
        {
            for (var i = 0; i < _pendingDestroy.Count; i++)
            {
                var host = _pendingDestroy[i];
                if (host == null)
                    continue;

                var filter = host.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                DestroyObject(host);
                if (mesh != null)
                    DestroyObject(mesh);
                _generatedRoots.Remove(host);
            }

            _pendingDestroy.Clear();
        }

        private static void DestroyObject(Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                Destroy(target);
            else
                DestroyImmediate(target);
        }

        /// <summary>
        ///     Rebuilds the volume registry from the current body lists.
        /// </summary>
        /// <remarks>
        ///     Rebuilt wholesale rather than patched, because the registry indexes bodies by POSITION and any removal
        ///     shifts every later index. Rebuilding is a linear pass over a few thousand bodies and happens once per
        ///     build, so the simplicity is worth more than the saved allocations.
        /// </remarks>
        private void RebuildRegistry()
        {
            _registry.Clear();
            _bodies.Clear();
            for (var i = 0; i < _oceanBodies.Count; i++)
                Register(_oceanBodies[i]);
            for (var i = 0; i < _lakeBodies.Count; i++)
                Register(_lakeBodies[i]);
            for (var i = 0; i < _riverBodies.Count; i++)
                Register(_riverBodies[i]);
            _metricsOceanBodies = _oceanBodies.Count;
        }

        private void Register(WaterBodyRuntime body)
        {
            if (body == null || !body.IsValid)
                return;
            _bodies.Add(body);
            _registry.Register(body);
        }

        // =====================================================================================================
        // Pipeline clear / teardown entry points
        // =====================================================================================================

        /// <summary>
        ///     Clears the rebuildable water content. Kept for interface compatibility with the pipeline's scoped reset.
        /// </summary>
        /// <remarks>
        ///     Water generation is full-map-only, so a scoped clear has nothing narrower to do than a full clear - and
        ///     pretending otherwise would leave a partial ocean behind and a registry that disagreed with the scene. The
        ///     scope is accepted and ignored on purpose; the stage descriptors already restrict water stages to
        ///     <c>FullMap</c>, so no narrower call can legitimately reach here.
        /// </remarks>
        public void Clear(WorldBuildScope scope) => ClearAll();

        /// <summary>Clears the ocean. Called by the reset stage on the content-only path.</summary>
        public void ClearOcean(WorldBuildScope scope) => ClearAll();

        /// <summary>Full teardown, including the persistent ocean hosts. Called on hub reset and session shutdown.</summary>
        public void TearDown() => ClearAll();

        /// <summary>Teardown of the ocean specifically. Same work as <see cref="TearDown"/> here.</summary>
        public void TearDownOcean() => ClearAll();

        /// <summary>
        ///     Destroys every generated object and empties the registry, leaving the component usable for a rebuild.
        /// </summary>
        /// <remarks>
        ///     Idempotent by construction: it consumes the tracked lists, so a second call finds them empty and does
        ///     nothing. Any generated folder left behind by a previous version of the system is swept as well, so a scene
        ///     saved with stale content recovers on the first clear rather than accumulating duplicates.
        /// </remarks>
        public void ClearAll()
        {
            _registry.Clear();
            _bodies.Clear();
            _oceanBodies.Clear();
            _lakeBodies.Clear();
            _riverBodies.Clear();
            _oceanChunks.Clear();

            for (var i = 0; i < _generatedRoots.Count; i++)
                DestroyObject(_generatedRoots[i]);
            _generatedRoots.Clear();

            SweepGeneratedFolders();

            _oceanBuilt = false;
            _inlandBuilt = false;
            _oceanBuildFingerprint = 0UL;
            _inlandBuildFingerprint = 0UL;
            _metricsOceanBodies = 0;
            _builtSeaLevelWorldY = float.NaN;

            _materials?.Dispose();
            _materials = null;
        }

        /// <summary>
        ///     Destroys any generated folder still present, so content from a build whose tracking was lost - a domain
        ///     reload, or a scene saved mid-build - cannot survive as orphaned water.
        /// </summary>
        private void SweepGeneratedFolders()
        {
            var parent = ResolveWaterRoot();
            if (parent == null)
                return;

            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                if (child == null || !IsGeneratedFolderName(child.name))
                    continue;
                DestroyObject(child.gameObject);
            }
        }

        private bool IsGeneratedFolderName(string candidate) =>
            candidate == _oceanFolderName || candidate == _lakeFolderName || candidate == _riverFolderName;

        /// <summary>
        ///     Resolves the parent for generated water: the serialized override when set, otherwise this component's own
        ///     GameObject.
        /// </summary>
        private Transform ResolveWaterRoot() => _waterRoot != null ? _waterRoot : transform;

        /// <summary>
        ///     Ensures a generated folder exists and returns it EMPTY.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Recreating rather than reusing is what keeps the reconciler's host accounting honest: a rebuild assumes the
        ///     only hosts that exist are the ones it just created, so a folder carrying last build's leftovers would
        ///     produce duplicates that the fingerprint gate can never reach.
        ///     </para>
        ///     <para>
        ///     IT IS PINNED TO THE WORLD ORIGIN, and that is load-bearing rather than tidiness. Every builder emits
        ///     ABSOLUTE world coordinates - the ocean sheet's vertices are literally <c>new Vector3(xz.x, seaLevel, xz.y)</c>
        ///     - and the hosts beneath it are parented at <c>localPosition = zero</c>. A folder that simply inherited its
        ///     parent's transform therefore displaced every vertex by wherever the water system happens to sit. Measured:
        ///     the builder stack is at (-1000, 2522.5, -1000), so the ocean rendered 2522 m ABOVE sea level and a
        ///     kilometre off in XZ, while its body records - which answer queries from the profile's sea level, not from
        ///     a transform - still reported the correct surface. That split, correct queries against a displaced render,
        ///     is why nothing in the logs looked wrong.
        ///     </para>
        /// </remarks>
        private Transform EnsureGeneratedFolder(string folderName)
        {
            var parent = ResolveWaterRoot();
            var existing = parent.Find(folderName);
            if (existing != null)
                DestroyObject(existing.gameObject);

            var folder = new GameObject(folderName);
            folder.transform.SetParent(parent, worldPositionStays: false);
            // World identity, not local: see the remark above. Setting the LOCAL transform to zero would leave the
            // folder wherever the parent is, which is exactly the displacement this avoids.
            //
            // THERE IS NO VERTICAL OFFSET PARAMETER, AND THAT IS THE POINT. One used to exist and was serialized on
            // this component, so it outlived the code that set it: the scene kept a stale -11.5 long after the field's
            // initializer had been corrected to zero, and the entire sea sheet rendered 11.5 m BELOW the sea level the
            // body records reported. Absolute-coordinate geometry has exactly one correct placement - world identity -
            // so there is nothing here for a per-scene value to legitimately tune.
            folder.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            folder.transform.localScale = Vector3.one;
            _generatedRoots.Add(folder);
            return folder.transform;
        }

        /// <summary>
        ///     Builds a real <see cref="Mesh"/> from generated data and hangs it on a new GameObject with a renderer.
        /// </summary>
        /// <remarks>
        ///     Also attaches a <see cref="WaterBodyVolume"/> carrying the body's identity, so the generated host is
        ///     self-describing: an inspector, a gizmo or another system can read which body it belongs to without reaching
        ///     into the water system.
        /// </remarks>
        /// <returns>The host, or null when the data produced no mesh.</returns>
        private static GameObject MaterializeMesh(
            Transform parent,
            string name,
            WaterMeshData data,
            Material material,
            WaterBodyRuntime body = null)
        {
            var mesh = data?.ToMesh(name);
            if (mesh == null)
                return null;

            var host = new GameObject(name);
            host.transform.SetParent(parent, worldPositionStays: false);
            host.transform.localPosition = Vector3.zero;
            host.transform.localRotation = Quaternion.identity;
            host.transform.localScale = Vector3.one;

            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            if (material != null)
            {
                renderer.sharedMaterial = material;
            }
            else if (!_warnedMissingMaterial)
            {
                // A HOST WITH NO MATERIAL IS INVISIBLE OR WRONG-LOOKING, AND SILENTLY SO. WaterMaterialSet returns null
                // materials when Shader.Find fails for BOTH the owned shader and its fallback, and this path then
                // produced a renderer with nothing assigned - a body that is registered, answers volume queries, and
                // draws something that looks nothing like water. Logged ONCE per domain rather than per body, because a
                // large map creates hundreds.
                _warnedMissingMaterial = true;
                Debug.LogWarning(
                    "[WorldWater] A generated water host was created with NO material, so it will render with Unity's " +
                    "default instead of water. Check that the owned water shader is importable and that " +
                    "WaterMaterialSet found one - it falls back silently only as far as its fallback shader exists.",
                    host);
            }
            // Water is authored, not lit by the shadow cascade: it casts nothing, and receiving shadows on a transparent
            // surface produces a hard shadow edge the shader cannot soften.
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            if (body != null)
                host.AddComponent<WaterBodyVolume>().Bind(body);
            return host;
        }
    }
}
