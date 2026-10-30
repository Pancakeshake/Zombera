using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Characters;
using Zombera.Systems;
using Debug = UnityEngine.Debug;

namespace Zombera.World
{
    /// <summary>
    ///     Single owner of the world's fence proxying: one component for the whole world,
    ///     which is how every other batching system in this project is shaped
    ///     (<c>AITickManager</c> ticks registered zombies, <c>WorkManager.AcquireTaskBuffer</c>
    ///     shares one candidate list across twenty workers). Nothing is added to a fence piece.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. Fences are 40% of every renderer in the built world - 51,435 of
    ///         130,178 - and the kit now carries a collider and a <c>StructureHealth</c> per
    ///         piece as well. All of that is wasted on a fence 300 m away that is a few pixels
    ///         tall. This swaps such a group to one merged proxy mesh.
    ///     </para>
    ///     <para>
    ///         IT REGISTERS BY SCANNING CONTAINERS, NOT BY MARKING PIECES. Adding a marker
    ///         component to 51,510 pieces to discover them would cost exactly what this system
    ///         exists to avoid. The fence hierarchy already names its containers: the world
    ///         builder parents every piece under <c>CityNamedAreas/&lt;Area_*&gt;/Fences</c>
    ///         (<c>CityPrefabResidentialLotBuilder.FencesOnly.cs</c>), so one walk finds all of
    ///         them and nothing is added to a prefab.
    ///     </para>
    ///     <para>
    ///         IT IS SAFE TO CREATE BLIND. Every field is a primitive or is discovered at
    ///         runtime, so <c>AddComponent</c> cannot leave a serialized reference null - the
    ///         same property that made <c>AITickManager</c> safe to provision and
    ///         <c>RegionManager</c> unsafe.
    ///     </para>
    /// </remarks>
    public sealed partial class FenceProxyManager : MonoBehaviour
    {
        [Header("Distance (metres)")]
        [Tooltip("A far group returns to its real pieces once the player is closer than this.")]
        [SerializeField] private float nearDistanceMeters = 90f;

        [Tooltip("A near group switches to its proxy once the player is further than this. " +
                 "Keep it clearly above nearDistanceMeters - the gap is the hysteresis band " +
                 "that stops a group flapping at the boundary.")]
        [SerializeField] private float farDistanceMeters = 130f;

        [Header("Timing")]
        [Tooltip("Seconds between distance passes. The swap is a flag toggle, not a rebuild, " +
                 "so this can be slow without the world visibly popping.")]
        [SerializeField] private float tickIntervalSeconds = 0.25f;

        [Tooltip("Seconds between retries when the fence containers are not in the scene yet.")]
        [SerializeField] private float registryRetrySeconds = 2f;

        private readonly List<FenceProxyGroup> _groups = new(512);
        private readonly Dictionary<Material, Material> _proxyMaterials = new(8);

        private readonly List<Renderer> _rendererScratch = new(256);
        private readonly List<Collider> _colliderScratch = new(256);
        private readonly List<MonoBehaviour> _scriptScratch = new(256);
        private readonly List<Transform> _containerScratch = new(512);
        private readonly List<Unit> _playerBuffer = new(4);

        private Transform _player;
        private float _nextTickAt;
        private float _nextRegistryAttemptAt;
        private bool _registryResolved;

        /// <summary>Containers registered, i.e. merged proxies that exist.</summary>
        public int GroupCount => _groups.Count;

        /// <summary>Fence pieces under management.</summary>
        public int PieceCount { get; private set; }

        /// <summary>Groups currently showing their proxy.</summary>
        public int GroupsFar { get; private set; }

        /// <summary>Renderers removed from the frame by the most recent pass.</summary>
        public int RenderersHidden { get; private set; }

        /// <summary>Colliders removed from the physics broadphase by the most recent pass.</summary>
        public int CollidersDisabled { get; private set; }

        /// <summary>MonoBehaviours disabled by the most recent pass.</summary>
        public int ScriptsDisabled { get; private set; }

        /// <summary>Milliseconds the one-off registry scan and merge took.</summary>
        public float RegistryBuildMs { get; private set; }

        /// <summary>Groups whose proxy was baked into the scene by the fence generator.</summary>
        public int AdoptedProxies { get; private set; }

        /// <summary>Groups whose proxy this component had to merge itself.</summary>
        public int BuiltProxies { get; private set; }

        /// <summary>Why the registry is not built yet, or empty once it is.</summary>
        public string RegistryNote { get; private set; } = "not attempted";

        private void Update()
        {
            if (Time.unscaledTime < _nextTickAt) return;
            _nextTickAt = Time.unscaledTime + Mathf.Max(0.02f, tickIntervalSeconds);

            if (!EnsureRegistry()) return;
            if (!EnsurePlayer()) return;

            TickSwaps();
        }

        private void OnEnable()
        {
            if (!_liveManagers.Contains(this)) _liveManagers.Add(this);
        }

        private void OnDisable()
        {
            _liveManagers.Remove(this);
            _lodDisabledColliders.Clear();
        }

        // ------------------------------------------------------------ registry

        private bool EnsureRegistry()
        {
            if (_registryResolved) return _groups.Count > 0;
            if (Time.unscaledTime < _nextRegistryAttemptAt) return false;

            _nextRegistryAttemptAt = Time.unscaledTime + registryRetrySeconds;

            var areasRoot = FindAreasRoot();
            if (areasRoot == null)
            {
                RegistryNote = "no CityNamedAreas root in the scene yet";
                return false;
            }

            var stopwatch = Stopwatch.StartNew();
            BuildGroups(areasRoot);
            stopwatch.Stop();

            RegistryBuildMs = (float)stopwatch.Elapsed.TotalMilliseconds;
            RegistryNote = _groups.Count > 0
                ? "built"
                : "CityNamedAreas found but it holds no 'Fences' containers";

            // Only latch once something was found: an empty world scene should keep retrying,
            // because the containers appear later in the streaming flow.
            _registryResolved = _groups.Count > 0;

            if (_registryResolved)
            {
                Debug.Log("[FenceProxyManager] registered groups=" + _groups.Count +
                          " pieces=" + PieceCount +
                          " adopted=" + AdoptedProxies + " built=" + BuiltProxies +
                          " buildMs=" + RegistryBuildMs.ToString("F1"));
            }

            return _registryResolved;
        }

        private void BuildGroups(Transform areasRoot)
        {
            _groups.Clear();
            PieceCount = 0;
            AdoptedProxies = 0;
            BuiltProxies = 0;

            _containerScratch.Clear();
            areasRoot.GetComponentsInChildren(true, _containerScratch);

            for (var i = 0; i < _containerScratch.Count; i++)
            {
                var candidate = _containerScratch[i];
                if (candidate == null) continue;
                if (!string.Equals(candidate.name, FenceProxyNaming.FencesContainerName, System.StringComparison.Ordinal)) continue;

                var group = FenceProxyGroup.Create(candidate, _rendererScratch, _colliderScratch, _scriptScratch);
                if (group == null) continue;

                if (!TryAttachProxy(group)) continue;

                _groups.Add(group);
                group.Owner = this;
                PieceCount += group.PieceCount;
            }
        }

        /// <summary>
        ///     Gives one group its proxy: ADOPTS the one the fence generator baked, or builds one
        ///     when the container has none. Returns false when the group has no geometry to
        ///     merge, so the caller skips it rather than registering a group that can never be
        ///     swapped.
        /// </summary>
        /// <remarks>
        ///     Adoption is what makes generation-time baking pay off. Before it existed this
        ///     merged every container on the first tick - 356 groups, 68,228 pieces, a measured
        ///     847 ms - whether or not the scene already carried the finished mesh.
        /// </remarks>
        private bool TryAttachProxy(FenceProxyGroup group)
        {
            if (TryAdoptBakedProxy(group))
            {
                AdoptedProxies++;
                return true;
            }

            if (!BuildProxy(group)) return false;

            BuiltProxies++;
            return true;
        }

        /// <summary>
        ///     Takes over a proxy baked into the scene by the fence generator. False when the
        ///     container has none, or has one that lost its mesh.
        /// </summary>
        private bool TryAdoptBakedProxy(FenceProxyGroup group)
        {
            var baked = group.Root.Find(FenceProxyNaming.ProxyObjectName);
            if (baked == null) return false;

            var filter = baked.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return false;

            var renderer = baked.GetComponent<MeshRenderer>();
            if (renderer == null) return false;

            // A baked proxy can reference a material asset deleted out from under it, and an
            // untextured proxy is harder to read than the pieces it stands in for.
            if (renderer.sharedMaterial == null)
                renderer.sharedMaterial =
                    GetProxyMaterial(FenceProxyMaterialBuilder.FirstMaterial(group.PieceRenderers));

            // Baked inactive, but a partially-applied run could have left it on. The pieces are
            // the canonical near state, so the swap always starts from there.
            baked.gameObject.SetActive(false);

            group.Proxy = baked.gameObject;
            group.ProxyIsBaked = true;
            return true;
        }

        /// <summary>Merges the group's pieces into a new proxy object at runtime.</summary>
        private bool BuildProxy(FenceProxyGroup group)
        {
            var mesh = FenceProxyMeshBuilder.Build(group.Root, group.PieceRenderers);
            if (mesh == null) return false;

            var proxy = new GameObject(FenceProxyNaming.ProxyObjectName);
            proxy.layer = 0;   // never layer 7: a blocker on the NavMesh layer would be baked
            proxy.transform.SetParent(group.Root, false);

            proxy.AddComponent<MeshFilter>().sharedMesh = mesh;

            var renderer = proxy.AddComponent<MeshRenderer>();
            renderer.sharedMaterial =
                GetProxyMaterial(FenceProxyMaterialBuilder.FirstMaterial(group.PieceRenderers));
            // Distance geometry: shadows off. Shadow casting is a per-renderer pass and a
            // fence 100 m out contributes nothing a player can read.
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            group.Proxy = proxy;
            group.ProxyIsBaked = false;
            proxy.SetActive(false);
            return true;
        }

        /// <summary>
        ///     An OPAQUE copy of a kit material, cached per source for the runtime path. The
        ///     rules themselves live in <see cref="FenceProxyMaterialBuilder" />, shared with the
        ///     city pipeline, which saves the same material as an asset because a proxy baked
        ///     into a scene cannot reference one that only exists in memory.
        /// </summary>
        private Material GetProxyMaterial(Material source)
        {
            if (source == null) return null;
            if (_proxyMaterials.TryGetValue(source, out var cached)) return cached;

            var proxy = FenceProxyMaterialBuilder.MakeOpaqueCopy(source);
            if (proxy == null) return null;

            _proxyMaterials[source] = proxy;
            return proxy;
        }

        // ------------------------------------------------------------ swapping

        private void TickSwaps()
        {
            var playerPosition = _player.position;
            var nearSqr = nearDistanceMeters * nearDistanceMeters;
            var farSqr = farDistanceMeters * farDistanceMeters;

            var farCount = 0;
            var hidden = 0;
            var colliders = 0;
            var scripts = 0;

            for (var i = 0; i < _groups.Count; i++)
            {
                var group = _groups[i];

                // SqrDistance measures to the CLOSEST point of the group's bounds, not its
                // centre. A long lot-edge run is over 100 m across, and a centre test would
                // keep the far end of a run the player is standing next to fully detailed.
                var sqr = group.WorldBounds.SqrDistance(playerPosition);

                var far = group.IsFar;
                if (!far && sqr > farSqr) far = true;
                else if (far && sqr < nearSqr) far = false;

                group.SetFar(far);
                if (!far) continue;

                farCount++;
                hidden += group.PieceCount;
                colliders += group.PieceColliders?.Length ?? 0;
                scripts += group.PieceScripts?.Length ?? 0;
            }

            GroupsFar = farCount;
            RenderersHidden = hidden;
            CollidersDisabled = colliders;
            ScriptsDisabled = scripts;
        }

        // ------------------------------------------------------------ lookups

        private static Transform FindAreasRoot()
        {
            // Deliberately NOT a typed find on the road-network builder. That would couple this
            // file to the assembly the city pipeline lives in, for no gain: the container has a
            // fixed name and the builder names it, so a name lookup is enough. Find searches the
            // whole hierarchy natively and is called at most once per registryRetrySeconds.
            var root = GameObject.Find(FenceProxyNaming.AreasContainerName);
            return root != null ? root.transform : null;
        }

        private bool EnsurePlayer()
        {
            if (_player != null) return true;
            if (UnitManager.Instance == null) return false;

            var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player, _playerBuffer);
            if (players.Count <= 0 || players[0] == null) return false;

            _player = players[0].transform;
            return true;
        }

        /// <summary>
        ///     Drops the registry so the next tick rebuilds it. For editor verification - the
        ///     scan is otherwise one-off, which is the point of it.
        /// </summary>
        public void InvalidateRegistry()
        {
            _registryResolved = false;
            _nextRegistryAttemptAt = 0f;
            RegistryNote = "invalidated";
        }

        // ------------------------------------------------------------ diagnostics

        /// <summary>
        ///     Builds the registry immediately, ignoring the retry throttle. Returns whether any
        ///     group was registered. Exists so the system can be verified in the EDITOR, where
        ///     <c>Update</c> does not run and there is no player unit to measure against.
        /// </summary>
        public bool BuildRegistryNow()
        {
            _nextRegistryAttemptAt = 0f;
            _registryResolved = false;
            return EnsureRegistry();
        }

        /// <summary>
        ///     Runs one swap pass from an explicit position instead of the player, and returns
        ///     the resulting counters. This is also the hook for tuning the two distances: pass
        ///     a candidate position and read <see cref="GroupsFar" /> / <see cref="RenderersHidden" />.
        /// </summary>
        public string SwapPassFrom(Vector3 position)
        {
            if (_groups.Count == 0) return "no groups registered (" + RegistryNote + ")";

            var save = _player;
            var probe = new GameObject("FenceProxyProbe");
            probe.transform.position = position;
            _player = probe.transform;

            TickSwaps();
            var summary = DescribePass();

            _player = save;
            DestroyObject(probe);

            return summary;
        }

        /// <summary>Human-readable snapshot of the last pass.</summary>
        public string DescribePass()
        {
            return "groups=" + _groups.Count +
                   " pieces=" + PieceCount +
                   " groupsFar=" + GroupsFar +
                   " renderersHidden=" + RenderersHidden +
                   " collidersDisabled=" + CollidersDisabled +
                   " scriptsDisabled=" + ScriptsDisabled;
        }

        /// <summary>
        ///     Destroys every proxy, restores the real pieces and clears the registry. Idempotent.
        ///     Needed because proxies are created at runtime and are not part of any prefab - a
        ///     verification pass that left them behind would leave the scene permanently altered.
        /// </summary>
        public void ReleaseProxies()
        {
            var released = 0;
            var destroyed = 0;

            for (var i = 0; i < _groups.Count; i++)
            {
                var group = _groups[i];
                if (group == null) continue;

                group.SetFar(false);

                // Only proxies this component created may be destroyed. A baked one is a scene
                // object the fence generator authored, so destroying it would delete part of the
                // generated world from a verification pass that is meant to be reversible.
                if (!group.ProxyIsBaked && group.Proxy != null)
                {
                    DestroyObject(group.Proxy);
                    destroyed++;
                }

                released++;
            }

            _groups.Clear();
            _proxyMaterials.Clear();
            _lodDisabledColliders.Clear();
            _registryResolved = false;
            RegistryNote = "released";
            PieceCount = 0;
            GroupsFar = 0;
            RenderersHidden = 0;
            CollidersDisabled = 0;
            ScriptsDisabled = 0;
            AdoptedProxies = 0;
            BuiltProxies = 0;

            Debug.Log("[FenceProxyManager] released " + released + " groups, destroyed " +
                      destroyed + " runtime-built proxies (baked ones left in the scene).");
        }

        private static void DestroyObject(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
