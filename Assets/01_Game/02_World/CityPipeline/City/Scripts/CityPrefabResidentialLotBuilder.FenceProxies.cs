#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     Bakes the merged distance proxy for each area's fences AT GENERATION TIME - the
    ///     .FenceProxies partial.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY HERE AND NOT AT RUNTIME. <c>FenceProxyManager</c> used to merge every one of
    ///         the world's fence containers on its first tick: 356 groups, 68,228 pieces, a
    ///         measured 847 ms of mesh building before anything could be swapped. That is work
    ///         the generator already has the geometry in hand for, and doing it here makes the
    ///         proxy a scene object a person can SEE and verify rather than something that
    ///         appears after the game starts.
    ///     </para>
    ///     <para>
    ///         THE MESH BECOMES AN ASSET, NOT A SCENE OBJECT. A <c>Mesh</c> built in the editor
    ///         and written only into a saved scene is a reference to an object with no home, and
    ///         it does not survive the reload intact. It is written into one bundle -
    ///         <c>FenceProxyMeshes.asset</c> - with one sub-asset per area, keyed by the area
    ///         name, so a partial rebuild (the pipeline's <c>AreaFilter</c>) replaces only the
    ///         areas it actually re-fenced and leaves every other area's mesh alone.
    ///     </para>
    ///     <para>
    ///         THE PROXY STARTS INACTIVE. The real pieces are the visible state; the manager
    ///         adopts this object, measures distance, and activates it. Baking it active would
    ///         draw every fence twice until the first swap pass ran.
    ///     </para>
    /// </remarks>
    internal static partial class CityPrefabResidentialLotBuilder
    {
        /// <summary>
        ///     The mesh bundle. One asset for the whole world, because 356 loose mesh assets is
        ///     356 files to review and to delete.
        /// </summary>
        private const string ProxyMeshBundlePath =
            "Assets/01_Game/02_World/Streaming/FenceProxies/FenceProxyMeshes.asset";

        private const string ProxyMeshFolder = "Assets/01_Game/02_World/Streaming/FenceProxies";

        private const string ProxyMaterialFolder = ProxyMeshFolder + "/Materials";

        /// <summary>Reused piece list - the bake is single-threaded and non-reentrant.</summary>
        private static readonly List<Renderer> FenceProxyRendererScratch = new(256);

        /// <summary>Opaque material assets this pass, keyed by the kit material they came from.</summary>
        private static readonly Dictionary<Material, Material> FenceProxyMaterialAssets = new(8);

        private static Mesh _proxyMeshBundle;
        private static int _fenceProxiesBaked;
        private static int _fenceProxiesSkipped;

        // ------------------------------------------------------------ pass lifecycle

        /// <summary>
        ///     Opens a bake pass. Called once per fence generation run, before any area is
        ///     walked, because the counters and the cached bundle are per pass.
        /// </summary>
        private static void BeginFenceProxyBake()
        {
            FenceProxyRendererScratch.Clear();
            FenceProxyMaterialAssets.Clear();
            _proxyMeshBundle = null;
            _fenceProxiesBaked = 0;
            _fenceProxiesSkipped = 0;

            // The bundle is NOT deleted. A run filtered to one area must leave every other
            // area's proxies pointing at meshes that still exist.
        }

        /// <summary>Closes a bake pass: persists the assets and reports what happened.</summary>
        private static void EndFenceProxyBake()
        {
            if (_fenceProxiesBaked > 0)
            {
                AssetDatabase.SaveAssets();
                Debug.Log("[CityPrefabResidentialLotBuilder] Fence proxies baked=" + _fenceProxiesBaked +
                          " skipped=" + _fenceProxiesSkipped + " (one per 'Fences' container).");
            }
            else if (_fenceProxiesSkipped > 0)
            {
                Debug.LogWarning("[CityPrefabResidentialLotBuilder] Fence proxies: none baked, " +
                                 _fenceProxiesSkipped + " container(s) had no mergeable geometry.");
            }

            FenceProxyRendererScratch.Clear();
            FenceProxyMaterialAssets.Clear();
            _proxyMeshBundle = null;
        }

        // ------------------------------------------------------------ one area

        /// <summary>
        ///     Bakes the proxy for one area's <c>Fences</c> container. Idempotent: re-running it
        ///     rebuilds the mesh and reuses both the proxy object and its material asset.
        /// </summary>
        private static void BakeFenceProxy(Transform areaTransform)
        {
            if (areaTransform == null) return;

            var fenceRoot = areaTransform.Find(FenceProxyNaming.FencesContainerName);
            if (fenceRoot == null) return;

            var proxy = EnsureFenceProxyObject(fenceRoot);
            CollectPieceRenderers(fenceRoot, proxy, FenceProxyRendererScratch);

            var mesh = FenceProxyMeshBuilder.Build(fenceRoot, FenceProxyRendererScratch);
            if (mesh == null)
            {
                _fenceProxiesSkipped++;
                return;
            }

            var saved = SaveProxyMesh(mesh, areaTransform.name);
            if (saved == null)
            {
                _fenceProxiesSkipped++;
                Object.DestroyImmediate(mesh);
                return;
            }

            proxy.GetComponent<MeshFilter>().sharedMesh = saved;
            proxy.GetComponent<MeshRenderer>().sharedMaterial =
                EnsureProxyMaterialAsset(FenceProxyMaterialBuilder.FirstMaterial(FenceProxyRendererScratch));

            // See the class remarks: the pieces stay canonical and visible until the player is
            // far enough away for the manager to activate this.
            proxy.gameObject.SetActive(false);

            _fenceProxiesBaked++;
        }

        /// <summary>
        ///     The container's proxy object, created on first bake and reused afterwards so
        ///     repeated generation does not stack proxies.
        /// </summary>
        private static Transform EnsureFenceProxyObject(Transform fenceRoot)
        {
            var existing = fenceRoot.Find(FenceProxyNaming.ProxyObjectName);
            if (existing != null) return existing;

            var proxyObject = new GameObject(FenceProxyNaming.ProxyObjectName);
            proxyObject.transform.SetParent(fenceRoot, false);
            CityGeneratedUndo.RegisterRoot(proxyObject, "Create Fence Proxy");

            // Never layer 7: a blocker on the NavMesh layer would be baked into the NavMesh.
            proxyObject.layer = 0;

            proxyObject.AddComponent<MeshFilter>();
            var renderer = proxyObject.AddComponent<MeshRenderer>();
            // Distance geometry: shadows off. Shadow casting is a per-renderer pass and a fence
            // 100 m out contributes nothing a player can read.
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            return proxyObject.transform;
        }

        /// <summary>
        ///     The container's REAL pieces: every renderer in the subtree except the proxy's own.
        ///     Filtering matters even on a first bake, because a re-run reaches an existing proxy.
        /// </summary>
        private static void CollectPieceRenderers(Transform fenceRoot, Transform proxy, List<Renderer> into)
        {
            into.Clear();
            fenceRoot.GetComponentsInChildren(true, into);

            var write = 0;
            for (var i = 0; i < into.Count; i++)
            {
                var renderer = into[i];
                if (renderer == null) continue;
                if (proxy != null && renderer.transform.IsChildOf(proxy)) continue;
                into[write++] = renderer;
            }

            into.RemoveRange(write, into.Count - write);
        }

        // ------------------------------------------------------------ assets

        /// <summary>
        ///     Writes the mesh into the shared bundle under a name derived from the area, so a
        ///     re-run replaces that area's sub-asset instead of accumulating a second one.
        /// </summary>
        private static Mesh SaveProxyMesh(Mesh mesh, string areaName)
        {
            var bundle = EnsureProxyMeshBundle();
            if (bundle == null) return null;

            mesh.name = "FenceProxy_" + areaName;
            RemoveSubAsset(bundle, mesh.name);

            AssetDatabase.AddObjectToAsset(mesh, bundle);
            EditorUtility.SetDirty(bundle);
            return mesh;
        }

        private static Mesh EnsureProxyMeshBundle()
        {
            if (_proxyMeshBundle != null) return _proxyMeshBundle;

            _proxyMeshBundle = AssetDatabase.LoadAssetAtPath<Mesh>(ProxyMeshBundlePath);
            if (_proxyMeshBundle != null) return _proxyMeshBundle;

            EnsureAssetFolder(ProxyMeshFolder);
            _proxyMeshBundle = new Mesh { name = "FenceProxyMeshes" };
            AssetDatabase.CreateAsset(_proxyMeshBundle, ProxyMeshBundlePath);
            return _proxyMeshBundle;
        }

        private static void RemoveSubAsset(Mesh bundle, string assetName)
        {
            var all = AssetDatabase.LoadAllAssetsAtPath(ProxyMeshBundlePath);
            for (var i = 0; i < all.Length; i++)
            {
                var candidate = all[i];
                if (candidate == null || ReferenceEquals(candidate, bundle)) continue;
                if (!string.Equals(candidate.name, assetName, System.StringComparison.Ordinal)) continue;

                AssetDatabase.RemoveObjectFromAsset(candidate);
                Object.DestroyImmediate(candidate);
                return;
            }
        }

        /// <summary>
        ///     The opaque material asset for one kit material. Reused when it exists, so the 356
        ///     proxies share a handful of materials rather than each getting their own.
        /// </summary>
        private static Material EnsureProxyMaterialAsset(Material source)
        {
            if (source == null) return null;
            if (FenceProxyMaterialAssets.TryGetValue(source, out var cached)) return cached;

            var fresh = FenceProxyMaterialBuilder.MakeOpaqueCopy(source);
            if (fresh == null) return null;

            EnsureAssetFolder(ProxyMaterialFolder);
            var path = ProxyMaterialFolder + "/" + SanitiseFileName(source.name) +
                       FenceProxyNaming.ProxyMaterialSuffix + ".mat";

            var asset = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (asset == null)
            {
                asset = fresh;
                AssetDatabase.CreateAsset(asset, path);
            }
            else
            {
                // CopySerialized keeps the GUID, so every proxy already pointing here keeps
                // pointing here - while the opaque settings are refreshed rather than assumed.
                EditorUtility.CopySerialized(fresh, asset);
                Object.DestroyImmediate(fresh);
                EditorUtility.SetDirty(asset);
            }

            FenceProxyMaterialAssets[source] = asset;
            return asset;
        }

        private static void EnsureAssetFolder(string folder)
        {
            var parts = folder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string SanitiseFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Fence";

            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var buffer = new System.Text.StringBuilder(name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                buffer.Append(System.Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return buffer.ToString();
        }
    }
}
#endif
