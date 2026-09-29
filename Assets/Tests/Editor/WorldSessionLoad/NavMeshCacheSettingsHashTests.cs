#region

using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Zombera.World;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The baked-NavMesh cache must still be the cache the runtime asks for.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS A TEST AND NOT A LOG LINE. The cache's safety property is that every input which changes the
    ///     baked triangulation is folded into the file name, so a settings change produces a name that does not
    ///     exist and the caller bakes instead. That property fails SILENTLY and in the most expensive direction:
    ///     the old files stay on disk, unused, while the loading stage goes back to rebuilding every tile. Measured
    ///     once already at 2.0-2.7 s per tile against an 80-tile queue - the whole 45 s Nav Mesh timeout.
    ///     <para>
    ///         So this test does not hardcode a hash. It reads the hash off the file names that are actually
    ///         shipped and compares it against the hash this build would compute, which is exactly the question
    ///         "will the runtime find this cache". Re-baking the cache under new settings updates the file names
    ///         and the test keeps passing; changing any hash input WITHOUT re-baking turns it red.
    ///     </para>
    /// </remarks>
    public sealed class NavMeshCacheSettingsHashTests
    {
        /// <summary>tile_&lt;x&gt;_&lt;z&gt;_a&lt;agentTypeId&gt;_&lt;settingsHash&gt;.asset</summary>
        private const string TileAssetSearchPattern = "tile_*.asset";

        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        [Test]
        public void CacheHash_MatchesTheHashEncodedInTheShippedFileNames()
        {
            var shippedHashes = ReadShippedCacheHashes();
            if (shippedHashes.Length == 0)
            {
                Assert.Ignore(
                    "No baked NavMesh tiles are present at '" + StreamingNavMeshTileService.NavMeshCacheFolderPath +
                    "', so there is no cache to be stale. Run the world-build NavMesh stage to produce one.");
            }

            var currentHash = ComputeHashFromDefaults();

            foreach (var shipped in shippedHashes.Distinct())
            {
                Assert.AreEqual(
                    shipped,
                    currentHash,
                    "The baked NavMesh cache on disk was built with settings hash '" + shipped +
                    "' but this build computes '" + currentHash + "'. Every lookup will miss and the loading " +
                    "stage will silently rebuild every tile from scratch. Re-run the world-build NavMesh stage to " +
                    "re-bake the cache for the current settings.");
            }
        }

        [Test]
        public void CacheHash_IsStableAcrossComputations()
        {
            // The hash is derived from resolved settings on every call, so it must not vary between two instances
            // of the same component with the same serialized values. If it did, no cache could ever be found.
            Assert.AreEqual(ComputeHashFromDefaults(), ComputeHashFromDefaults());
        }

        /// <summary>
        ///     The hash this build would look for, computed from a component whose serialized values are the code
        ///     defaults - which is what the shipped cache was produced from.
        /// </summary>
        /// <remarks>
        ///     The probe object is created INACTIVE on purpose: <c>AddComponent</c> on an inactive GameObject defers
        ///     Awake and OnEnable, and this component's OnEnable publishes a process-wide bake hook and subscribes to
        ///     road and tile-stream events. A test must not do any of that, and it does not need to - the settings
        ///     hash reads only serialized fields plus the active NavMesh build settings, all of which are already
        ///     populated at construction.
        /// </remarks>
        private string ComputeHashFromDefaults()
        {
            _root = new GameObject("navmesh-cache-hash-probe");
            _root.SetActive(false);

            var service = _root.AddComponent<StreamingNavMeshTileService>();
            var hash = service.ResolveNavMeshCacheSettingsHashForDiagnostics();
            return hash.ToString("x8");
        }

        private static string[] ReadShippedCacheHashes()
        {
            var projectRoot = Directory.GetParent(Application.dataPath);
            if (projectRoot == null) return System.Array.Empty<string>();

            var folder = Path.Combine(projectRoot.FullName, StreamingNavMeshTileService.NavMeshCacheFolderPath);
            if (!Directory.Exists(folder)) return System.Array.Empty<string>();

            var files = Directory.GetFiles(folder, TileAssetSearchPattern);
            var hashes = new string[files.Length];

            for (var i = 0; i < files.Length; i++)
            {
                var name = Path.GetFileNameWithoutExtension(files[i]);
                var separator = name.LastIndexOf('_');
                hashes[i] = separator >= 0 && separator < name.Length - 1
                    ? name.Substring(separator + 1)
                    : string.Empty;
            }

            return hashes;
        }
    }
}
