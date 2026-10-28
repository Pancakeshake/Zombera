// ZombieSpawner.UmaBodies.cs
// UMA body source for ZombieSpawner: one lazy per-session cache, weighted body picks, and the
// explicit-prefab spawn seam the turn service uses. UMA is the default source; the authored prefab
// chain is the empty-catalogue / opt-out fallback.

#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Data;

#endregion

namespace Zombera.AI
{
    public sealed partial class ZombieSpawner
    {
        [SerializeField] private ZombieBodySource _bodySource = ZombieBodySourceOverride.Default;
        [SerializeField] private UmaZombieBodyCatalog _umaBodyCatalog;
        [SerializeField] private int _umaSessionBodyCap = 32;

        [Tooltip("0 derives a session seed from Environment.TickCount once, when the body cache is first used.")]
        [SerializeField] private int _umaSessionSeed;

        // Built once on first use. The candidate and prefab lists stay index-aligned, so a position
        // returned by ZombieBodySelector addresses both.
        private readonly List<BodyCandidate> _umaCandidates = new();
        private readonly List<BodyCandidate> _umaCandidateScratch = new();
        private readonly List<ZombieController> _umaPrefabs = new();
        private readonly List<int> _umaSubset = new();

        private ZombieBodySource _umaEffectiveSource;
        private bool _umaCacheBuilt;
        private bool _loggedUmaCatalogForward;
        private bool _loggedUmaCatalogSource;

        // Catalogue provenance for the serialized > forwarded > Resources rule.
        private bool _umaCatalogForwarded;
        private bool _umaCatalogFromResources;
        private bool _umaResourcesCatalogQueried;

        // One fallback warning per session, not one per spawner: an empty catalogue is a project-wide fact.
        private static bool _umaFallbackLogged;

        /// <summary>
        ///     Adopts a catalogue the owner (ZombieManager) resolved, when this spawner has none of its own.
        ///     Idempotent: a repeat with the adopted catalogue is a no-op, and this spawner's serialized
        ///     catalogue always wins. The first adoption logs once.
        /// </summary>
        /// <returns>True when this call installed the catalogue, so the caller can rebuild derived plans.</returns>
        public bool SetUmaBodyCatalog(UmaZombieBodyCatalog catalog)
        {
            if (catalog == null) return false;

            var installed = false;

            // A forwarded catalogue beats one this spawner loaded from Resources, but never one assigned
            // in the Inspector.
            if (_umaBodyCatalog == null || (_umaCatalogFromResources && !_umaCatalogForwarded))
            {
                _umaBodyCatalog = catalog;
                _umaCatalogForwarded = true;
                _umaCatalogFromResources = false;
                // A catalogue that arrives after the cache was built (empty fallback) must be picked up.
                _umaCacheBuilt = false;
                installed = true;
            }

            if (!installed || _loggedUmaCatalogForward) return installed;

            _loggedUmaCatalogForward = true;
            Debug.Log(
                $"[ZombieSpawner] UMA body catalogue '{catalog.name}' received from ZombieManager " +
                $"({catalog.Entries.Count} entries).",
                this);

            return installed;
        }

        /// <summary>
        /// True when the effective body source is UMA and the catalogue yielded at least one spawnable body.
        /// </summary>
        public bool UsesUmaBodies
        {
            get
            {
                EnsureUmaCache();
                return _umaEffectiveSource == ZombieBodySource.UmaBaked && _umaCandidates.Count > 0;
            }
        }

        /// <summary>
        /// Spawns one zombie from an explicitly resolved prefab. A null prefab falls back to the normal
        /// type-driven spawn, so a caller never has to duplicate the resolution chain.
        /// </summary>
        public ZombieController SpawnZombieFromPrefab(
            ZombieController prefab,
            ZombieType tuning,
            Vector3 position,
            float yawDegrees)
        {
            return prefab != null
                ? SpawnResolved(prefab, tuning, position, yawDegrees)
                : SpawnZombie(tuning, position);
        }

        /// <summary>Resolves a catalogue body by the stable id persisted in saves.</summary>
        public bool TryResolveUmaBodyById(string bodyId, out ZombieController prefab)
        {
            EnsureUmaCache();
            prefab = null;

            if (string.IsNullOrEmpty(bodyId)) return false;

            var position = ZombieBodySelector.FindBodyId(_umaCandidates, bodyId);
            if (position < 0) return false;

            prefab = _umaPrefabs[position];
            return prefab != null;
        }

        /// <summary>
        /// Resolves the closest catalogue body to a described appearance. A null race takes the weighted
        /// pick instead, so an unknown appearance still gets a body.
        /// </summary>
        public bool TryResolveClosestUmaBody(string raceOrNull, Color skin, out ZombieController prefab)
        {
            if (raceOrNull == null) return TryResolveUmaBodyForType(null, out prefab);

            EnsureUmaCache();
            prefab = null;

            if (_umaEffectiveSource != ZombieBodySource.UmaBaked) return false;

            var position = ZombieBodySelector.ClosestMatch(_umaCandidates, _umaSubset, raceOrNull, skin, null);
            if (position < 0) return false;

            prefab = _umaPrefabs[position];
            return prefab != null;
        }

        /// <summary>
        /// Appends every prefab in this session's body subset to <paramref name="output" /> and returns how
        /// many were added. The list is not cleared, so callers can collect from several spawners.
        /// </summary>
        public int CopyUmaSessionPrefabs(List<ZombieController> output)
        {
            EnsureUmaCache();
            if (output == null) return 0;
            if (_umaEffectiveSource != ZombieBodySource.UmaBaked) return 0;

            var added = 0;

            for (var i = 0; i < _umaSubset.Count; i++)
            {
                var prefab = _umaPrefabs[_umaSubset[i]];
                if (prefab == null) continue;

                output.Add(prefab);
                added++;
            }

            return added;
        }

        /// <summary>
        /// Weighted pick from the session subset. The type does not filter the catalogue yet; it is kept in
        /// the signature so per-type body policy can be added without changing the resolution chain.
        /// </summary>
        private bool TryResolveUmaBodyForType(ZombieType type, out ZombieController prefab)
        {
            EnsureUmaCache();
            prefab = null;

            if (_umaEffectiveSource != ZombieBodySource.UmaBaked || _umaSubset.Count == 0) return false;

            var position = ZombieBodySelector.PickWeighted(
                _umaCandidates, _umaSubset, null, UnityEngine.Random.value);

            if (position < 0) return false;

            prefab = _umaPrefabs[position];
            return prefab != null;
        }

        private void EnsureUmaCache()
        {
            if (_umaCacheBuilt) return;

            _umaCandidates.Clear();
            _umaCandidateScratch.Clear();
            _umaPrefabs.Clear();
            _umaSubset.Clear();

            var catalogCount = 0;
            var catalogSource = ResolveBodyCatalog();

            if (_umaBodyCatalog != null)
            {
                catalogCount = _umaBodyCatalog.Entries.Count;
                _umaBodyCatalog.BuildCandidates(_umaCandidateScratch);
                ResolveUmaPrefabs();
            }

            LogCatalogSourceOnce(catalogSource);

            // UMA is the default; the command line and the session override are the escape hatches. A
            // catalogue that is missing or yielded no spawnable prefab resolves to retopo, so a missing bake
            // never means "no zombies".
            var args = System.Environment.GetCommandLineArgs();
            var requested = ZombieBodySourceOverride.Resolve(_bodySource, args);
            _umaEffectiveSource = ZombieBodySourceOverride.ResolveEffective(
                _bodySource, args, _umaCandidates.Count);

            if (requested == ZombieBodySource.UmaBaked && _umaEffectiveSource == ZombieBodySource.Retopo)
                LogUmaFallbackOnce(catalogCount);

            var sessionSeed = _umaSessionSeed != 0 ? _umaSessionSeed : System.Environment.TickCount;
            ZombieBodySelector.SelectSessionSubset(
                _umaCandidates, _umaSessionBodyCap, sessionSeed, _umaSubset);

            _umaCacheBuilt = true;

            Debug.Log(
                $"[ZombieSpawner] UMA bodies: source={_umaEffectiveSource}, catalog={catalogCount}, " +
                $"valid={_umaCandidates.Count}, subset={_umaSubset.Count}.",
                this);
        }

        /// <summary>
        ///     Resolves the catalogue this spawner uses. A serialized or forwarded catalogue needs no load;
        ///     only an otherwise-empty spawner reads Resources, once, and caches a miss too.
        /// </summary>
        private UmaBodyCatalogSource ResolveBodyCatalog()
        {
            if (_umaBodyCatalog == null && !_umaResourcesCatalogQueried)
            {
                _umaResourcesCatalogQueried = true;

                var loaded = Resources.Load<UmaZombieBodyCatalog>(UmaZombieBodyCatalog.ResourcesName);
                if (loaded != null)
                {
                    _umaBodyCatalog = loaded;
                    _umaCatalogFromResources = true;
                }
            }

            var hasSerialized = _umaBodyCatalog != null && !_umaCatalogForwarded && !_umaCatalogFromResources;
            var resourcesFound = _umaCatalogFromResources && _umaBodyCatalog != null;

            return UmaBodyCatalogSourceResolver.Resolve(hasSerialized, _umaCatalogForwarded, resourcesFound);
        }

        private void LogCatalogSourceOnce(UmaBodyCatalogSource source)
        {
            if (_loggedUmaCatalogSource || source == UmaBodyCatalogSource.None) return;

            _loggedUmaCatalogSource = true;
            Debug.Log($"[ZombieSpawner] UMA body catalogue source={source} '{_umaBodyCatalog.name}'.", this);
        }

        /// <summary>
        /// One warning per session when UMA was requested but no spawnable body exists. Without it the
        /// fallback is invisible and the game silently keeps the old retopo models.
        /// </summary>
        private void LogUmaFallbackOnce(int catalogCount)
        {
            if (_umaFallbackLogged) return;

            _umaFallbackLogged = true;

            Debug.LogWarning(
                "[ZombieSpawner] UMA is the default zombie source but the body catalogue has no spawnable " +
                $"prefab (entries={catalogCount}). Falling back to the authored retopo zombie prefab until a " +
                "UMA catalogue is assigned; bake the UMA zombies and wire the catalogue to use them.",
                this);
        }

        /// <summary>
        /// Turns each built candidate into a spawnable controller, skipping an entry whose prefab has no
        /// <see cref="ZombieController" />. Valid candidates keep their index, so the subset stays aligned.
        /// </summary>
        private void ResolveUmaPrefabs()
        {
            var entries = _umaBodyCatalog.Entries;
            var candidate = 0;
            var missing = 0;
            string firstMissing = null;

            for (var i = 0; i < entries.Count && candidate < _umaCandidateScratch.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || entry.zombiePrefab == null) continue;

                var built = _umaCandidateScratch[candidate++];
                var controller = entry.zombiePrefab.GetComponent<ZombieController>();

                if (controller == null)
                {
                    missing++;
                    if (firstMissing == null) firstMissing = entry.zombiePrefab.name;
                    continue;
                }

                _umaCandidates.Add(new BodyCandidate(
                    _umaCandidates.Count,
                    built.BodyId,
                    built.Race,
                    built.Skin,
                    built.WardrobeGuids,
                    built.Weight,
                    built.IsTwin));
                _umaPrefabs.Add(controller);
            }

            if (missing == 0) return;

            Debug.LogWarning(
                $"[ZombieSpawner] Skipped {missing} UMA body prefab(s) with no ZombieController " +
                $"(first: '{firstMissing}').",
                this);
        }
    }
}
