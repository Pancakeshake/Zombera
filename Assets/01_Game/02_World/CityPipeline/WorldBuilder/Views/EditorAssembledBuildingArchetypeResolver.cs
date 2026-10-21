#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Views
{
    [AddComponentMenu("Zombera/World/Editor Assembled Building Archetype Resolver")]
    [DisallowMultipleComponent]
    public sealed class EditorAssembledBuildingArchetypeResolver : MonoBehaviour, IBuildingArchetypeResolver
    {
        [SerializeField] private CityPrefabRoadNetworkBuilder _builder;
        [SerializeField] private bool _preferProxyPrefabs = true;
        [SerializeField] private float _proxySwapDistanceMeters = 10f;
        [SerializeField] private bool _proxySwapOnFirstDamage = true;
        [SerializeField] private bool _ensureStructureHealth = true;
        [SerializeField] private float _structureMaxHealth = 250f;
        [SerializeField] private bool _ensureBuildPiece = true;
        [SerializeField] private BuildPieceCategory _buildPieceCategory = BuildPieceCategory.Other;

        private readonly List<CityAssembledBuildingCatalogEntry> _entries = new();
        private bool _loaded;
        private bool _loggedEmptyCatalog;
        private bool _loggedNoProxyEntries;

        public void Configure(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder != null)
                _builder = builder;

            _loaded = false;
            _entries.Clear();
        }

        public bool TryResolve(BuildingState building, out BuildingArchetypeResolution resolution)
        {
            resolution = default;
            if (building == null || !EnsureCatalogLoaded())
                return false;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry?.prefab == null || !Matches(entry, building))
                    continue;

                resolution = CreateResolution(building, entry);
                return resolution.IsValid;
            }

            return false;
        }

        /// <summary>
        ///     Loads the assembled building catalog once, and only latches once the load actually produced entries.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         LATCH ON SUCCESS, NOT ON ATTEMPT. This used to set <c>_loaded = true</c> before the load was
        ///         known to have worked, so ONE call made while the builder or catalog was not ready disabled
        ///         archetype resolution - and therefore proxy placement - for the rest of the editor session,
        ///         silently. Measured 2026-10-17: the built scene held 68,228 StructureHealth and ZERO BuildPiece
        ///         while every configuration gate said "use proxies" (catalog 48/48 wired, useProxyPrefabs=1,
        ///         proxy folders correct, _preferProxyPrefabs=true). <c>BuildPiece</c> being zero was the tell:
        ///         this resolver sets <c>_ensureBuildPiece</c>, so anything it created would have one. The content
        ///         was placed from an entry list cached before the wiring existed.
        ///     </para>
        ///     <para>
        ///         A failed load is now a miss, so the next call retries. That is cheap - the catalog is a folder
        ///         scan the world build already performs - and it means fixing the catalog takes effect without
        ///         restarting the editor.
        ///     </para>
        ///     <para>
        ///         The no-proxy warning exists because the other half of the same failure is quieter still: a
        ///         catalog whose entries load fine but whose <c>proxyPrefab</c> fields are all null resolves every
        ///         building to its FULL prefab, and nothing anywhere reports it.
        ///     </para>
        /// </remarks>
        private bool EnsureCatalogLoaded()
        {
            if (_loaded)
                return _entries.Count > 0;

            _entries.Clear();

            if (_builder == null)
                return false;

            var loaded = _builder.LoadWorldStateBuildingCatalog();
            if (loaded == null || loaded.Count == 0)
                return false;

            var withProxy = 0;
            for (var i = 0; i < loaded.Count; i++)
            {
                if (loaded[i]?.prefab == null)
                    continue;

                _entries.Add(loaded[i]);
                if (loaded[i].proxyPrefab != null)
                    withProxy++;
            }

            _loaded = _entries.Count > 0;

            if (!_loaded && !_loggedEmptyCatalog)
            {
                _loggedEmptyCatalog = true;
                Debug.LogWarning(
                    "[EditorAssembledBuildingArchetypeResolver] Assembled building catalog resolved to 0 usable " +
                    "entries. Archetype resolution will retry on each call instead of latching, but no building " +
                    "can be resolved - and no proxy can be used - until it returns entries.", this);
            }

            if (_loaded && _preferProxyPrefabs && withProxy == 0 && !_loggedNoProxyEntries)
            {
                _loggedNoProxyEntries = true;
                Debug.LogWarning(
                    "[EditorAssembledBuildingArchetypeResolver] Loaded " + _entries.Count + " building entr(ies) " +
                    "but NONE has a proxy, so every placement will instantiate the FULL destructible prefab. " +
                    "Check that proxies exist under the streetscape config's proxyPrefabFolder and that their " +
                    "names match '<Source>_<hash8>_Proxy'.", this);
            }

            return _loaded;
        }

        private BuildingArchetypeResolution CreateResolution(
            BuildingState building,
            CityAssembledBuildingCatalogEntry entry)
        {
            var usesProxy = _preferProxyPrefabs && entry.proxyPrefab != null;
            var prefab = usesProxy ? entry.proxyPrefab : entry.prefab;
            return new BuildingArchetypeResolution(
                building.archetypeId,
                prefab,
                entry.prefab,
                usesProxy,
                _proxySwapDistanceMeters,
                _proxySwapOnFirstDamage,
                _ensureStructureHealth,
                _structureMaxHealth,
                _ensureBuildPiece,
                _buildPieceCategory);
        }

        private static bool Matches(CityAssembledBuildingCatalogEntry entry, BuildingState building)
        {
            return MatchesId(entry.assetPath, building.archetypeId) ||
                   MatchesId(entry.id, building.archetypeId) ||
                   MatchesId(entry.id, building.typeId) ||
                   MatchesPrefabName(entry.prefab, building.archetypeId) ||
                   MatchesPrefabName(entry.prefab, building.typeId) ||
                   MatchesPrefabName(entry.proxyPrefab, building.archetypeId) ||
                   MatchesPrefabName(entry.proxyPrefab, building.typeId);
        }

        private static bool MatchesPrefabName(GameObject prefab, string candidate) =>
            prefab != null && MatchesId(prefab.name, candidate);

        private static bool MatchesId(string expected, string candidate)
        {
            return !string.IsNullOrWhiteSpace(expected) &&
                   !string.IsNullOrWhiteSpace(candidate) &&
                   string.Equals(expected, candidate, StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
