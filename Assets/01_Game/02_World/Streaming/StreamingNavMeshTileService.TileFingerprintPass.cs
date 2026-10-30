#if UNITY_EDITOR
// StreamingNavMeshTileService.TileFingerprintPass.cs
// Scope: ONE world-build pipeline pass's fingerprint state - the per-pass content-hash memo, the per-tile/per-agent
// cache-read decisions, the manifest, and the counters the bake report prints.
//
// WHY A PASS OBJECT. The fingerprint must be computed from the exact source list BuildNavMeshSources returns, so it
// has to run between that call and BuildAndRegisterInstances - inside BakeTileDetailed, which is also the RUNTIME bake.
// A pass object that only exists during a cache-policy pipeline bake makes that shared method a no-op at runtime: the
// pass is null, so nothing is hashed and the ordinary cache path is untouched.
//
// WHY THE MEMO IS PER PASS. A 256 m tile can carry thousands of blocker sources and up to 4096 colliders can hit one
// tile; those meshes are SHARED with every neighbouring tile. Hashing each mesh once per pass instead of once per
// source is what keeps the fingerprint cheap enough to run on 143 tiles.

using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>Per-tile fingerprint decisions and the report counters, for one pipeline pass.</summary>
        private sealed class TileFingerprintPass
        {
            private readonly StreamingNavMeshTileService _owner;
            private readonly int _settingsHash;
            private readonly NavMeshTileFingerprintManifest _manifest;
            private readonly Dictionary<int, SourceContentHash> _contentHashes = new();
            private readonly Dictionary<int, bool> _decisions = new();
            private readonly Dictionary<int, ulong> _fingerprintsByAgentType = new();

            /// <summary>
            ///     Tiles this pass MISSed at least one agent type for, in bake order. The count is already in the
            ///     report; the coordinates are what a caller can act on - the slot parity probe writes them out so
            ///     a human can compare those tiles' cache assets instead of guessing which 34 of 143 they were.
            /// </summary>
            private readonly List<WorldTileCoord> _missCoords = new();

            private TileFingerprintPass(
                StreamingNavMeshTileService owner,
                int settingsHash,
                NavMeshTileFingerprintManifest manifest)
            {
                _owner = owner;
                _settingsHash = settingsHash;
                _manifest = manifest;
            }

            /// <summary>Per-agent HITs: the fingerprint matched and the asset file identity still matched.</summary>
            public int Hits { get; private set; }

            /// <summary>Per-agent MISSes: the tile's bake will run and its entry will be rewritten.</summary>
            public int Misses { get; private set; }

            /// <summary>Sources whose content had to be fingerprinted weakly (unreadable Mesh, unknown object).</summary>
            public int WeakFingerprints { get; private set; }

            /// <summary>Total milliseconds spent computing fingerprints, for the report.</summary>
            public float FingerprintMs { get; private set; }

            public bool ManifestLoaded => _manifest.Loaded;

            public int ManifestEntryCount => _manifest.Count;

            /// <summary>
            ///     Loads this generation's manifest once, before the first tile. Never per tile, never per agent.
            /// </summary>
            public static TileFingerprintPass Begin(StreamingNavMeshTileService owner)
            {
                var settingsHash = owner.ResolveNavMeshCacheSettingsHash();
                return new TileFingerprintPass(
                    owner, settingsHash, NavMeshTileFingerprintManifest.Load(settingsHash));
            }

            /// <summary>The cache-read decision for one agent type, or false when it was never computed.</summary>
            public bool TryGetDecision(int agentTypeId, out bool hit) => _decisions.TryGetValue(agentTypeId, out hit);

            /// <summary>
            ///     Computes this tile's per-source hashes and per-agent fingerprints and resolves each against the
            ///     manifest. Called after BuildNavMeshSources, from BakeTileDetailed.
            /// </summary>
            public void BeginTile(
                WorldTileCoord coord,
                Bounds planarBounds,
                List<NavMeshBuildSource> sources,
                HashSet<int> agentTypeIds)
            {
                var watch = Stopwatch.StartNew();
                _decisions.Clear();
                _fingerprintsByAgentType.Clear();

                // SIZED FROM THE SOURCE LIST, so the fingerprint is complete by construction: every source the bake
                // will consume gets one hash. CombineSourceHashes sorts this buffer in place, which is why it is a
                // fresh array per tile rather than the owner's reused source list.
                var perSource = new ulong[sources.Count];
                for (var i = 0; i < sources.Count; i++)
                {
                    var source = sources[i];
                    var content = ResolveContentHash(source.sourceObject);
                    if (content.Weak) WeakFingerprints++;

                    perSource[i] = NavMeshTileFingerprintRules.HashSource(
                        (int)source.shape, source.area, _owner.TransformFloats(source.transform),
                        source.size.x, source.size.y, source.size.z, content.Hash);
                }

                var center = planarBounds.center;
                var size = planarBounds.size;
                var tileMiss = false;
                foreach (var agentTypeId in agentTypeIds)
                {
                    var fingerprint = NavMeshTileFingerprintRules.ComputeFingerprint(
                        _settingsHash, agentTypeId,
                        center.x, center.y, center.z, size.x, size.y, size.z,
                        perSource, sources.Count);

                    _fingerprintsByAgentType[agentTypeId] = fingerprint;

                    // A HIT allows the NORMAL cache read, which still checks CachedBoundsMatch. A MISS bypasses that
                    // read, so Recast rebuilds and TryWriteCachedTileNavMesh rewrites this entry. A hit that the bounds
                    // check then rejects falls through to the same build and updates the entry there.
                    var hit = _manifest.TryHit(
                        _owner.BuildNavMeshCacheAssetPath(coord, agentTypeId), fingerprint);
                    _decisions[agentTypeId] = hit;
                    if (hit)
                    {
                        Hits++;
                    }
                    else
                    {
                        Misses++;
                        tileMiss = true;
                    }
                }

                if (tileMiss) _missCoords.Add(coord);

                watch.Stop();
                FingerprintMs += (float)watch.Elapsed.TotalMilliseconds;
            }

            /// <summary>
            ///     The MISSed tiles as <c>x,z;x,z</c>, or <c>none</c> when every tile hit.
            /// </summary>
            /// <remarks>
            ///     Deliberately parseable and space-free: the bake report is a single line of <c>token=value</c>
            ///     pairs, so a value with spaces in it would truncate the token after it (and the parity probe reads
            ///     tokens by scanning to the next space).
            /// </remarks>
            public string FormatMissTileCoords()
            {
                if (_missCoords.Count == 0) return "none";

                var builder = new StringBuilder(_missCoords.Count * 9);
                for (var i = 0; i < _missCoords.Count; i++)
                {
                    if (i > 0) builder.Append(';');
                    builder.Append(_missCoords[i].X);
                    builder.Append(',');
                    builder.Append(_missCoords[i].Z);
                }

                return builder.ToString();
            }

            /// <summary>Records a cache asset this pass wrote, under the fingerprint already computed for its tile.</summary>
            public void RecordWritten(string assetPath, int agentTypeId)
            {
                if (_fingerprintsByAgentType.TryGetValue(agentTypeId, out var fingerprint))
                    _manifest.RecordWritten(assetPath, fingerprint);
            }

            /// <summary>Drops an entry whose asset was just deleted (a tile that became fully submerged).</summary>
            public void ForgetAsset(string assetPath) => _manifest.Forget(assetPath);

            /// <summary>Drops entries whose assets no longer exist, after a generation prune.</summary>
            public void DropMissingAssets() =>
                _manifest.DropMissingAssets(StreamingNavMeshTileService.NavMeshCacheAssetRoot);

            /// <summary>Records this pass's outcome in the manifest, for c3's player-build gate.</summary>
            public void RecordPassOutcome(bool complete, string utcIso, string summary) =>
                _manifest.RecordPassOutcome(complete, utcIso, summary);

            /// <summary>Writes the manifest once per pass; a later call is a no-op unless an entry changed.</summary>
            public void Save() => _manifest.Save();

            private SourceContentHash ResolveContentHash(UnityEngine.Object sourceObject)
            {
                if (sourceObject == null) return _owner.ComputeSourceContentHash(null);

                var instanceId = sourceObject.GetInstanceID();
                if (_contentHashes.TryGetValue(instanceId, out var cached)) return cached;

                var computed = _owner.ComputeSourceContentHash(sourceObject);
                _contentHashes[instanceId] = computed;
                return computed;
            }
        }

        /// <summary>
        ///     The fingerprint counters, captured before the pass is released so the baked report describes this bake.
        /// </summary>
        private readonly struct TileFingerprintReport
        {
            public readonly int Hits;
            public readonly int Misses;
            public readonly int WeakFingerprints;
            public readonly float FingerprintMs;
            public readonly int ManifestEntries;
            public readonly bool ManifestLoaded;

            /// <summary>MISSed tile coordinates as <c>x,z;x,z</c>, or <c>none</c>.</summary>
            public readonly string MissTileCoords;

            private TileFingerprintReport(
                int hits, int misses, int weakFingerprints, float fingerprintMs,
                int manifestEntries, bool manifestLoaded, string missTileCoords)
            {
                Hits = hits;
                Misses = misses;
                WeakFingerprints = weakFingerprints;
                FingerprintMs = fingerprintMs;
                ManifestEntries = manifestEntries;
                ManifestLoaded = manifestLoaded;
                MissTileCoords = missTileCoords;
            }

            /// <summary>Zeroed counters when this bake was not a cache-policy pipeline pass.</summary>
            public static TileFingerprintReport Capture(TileFingerprintPass pass) =>
                pass == null
                    ? default
                    : new TileFingerprintReport(
                        pass.Hits, pass.Misses, pass.WeakFingerprints, pass.FingerprintMs,
                        pass.ManifestEntryCount, pass.ManifestLoaded, pass.FormatMissTileCoords());
        }
    }
}
#endif
