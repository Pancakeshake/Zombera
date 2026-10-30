#if UNITY_EDITOR
// NavMeshTileFingerprintManifest.cs
// Scope: the per-settings-generation manifest that says which cached tile asset was built from which bake inputs.
//
// WHY A MANIFEST AND NOT JUST A FILE NAME. c2 must re-use a cached tile when its bake inputs are unchanged and rebuild
// it when they changed. A fingerprint alone could be encoded in the file name, but the name is also the resource path
// the RUNTIME loads, and the runtime must keep loading exactly one name per tile/agent/generation. The manifest is the
// editor-side sidecar: fingerprints-<settingsHash>.json in Library/ZomberaNavMeshTileCache/.
//
// WHY LIBRARY. It is local, gitignored and per clone. A clone without it simply has no HITs, so its first pipeline bake
// rebuilds every tile once and writes the manifest - the safe direction. Nothing here is ever committed.
//
// WHY LENGTH + LAST-WRITE UTC TICKS. A fingerprint match alone assumes the asset on disk is still the one the manifest
// describes. Length and mtime catch an asset overwritten by a different generation, a partially copied clone, or a
// tool that rewrote the file without the manifest. All three comparisons are exact; this is metadata, not geometry.
//
// WHY FAILURES ARE WARNED, NOT THROWN. A read-only Library must not make a world build fail; the manifest only saves
// work for NEXT time, so a save failure degrades to a full re-bake.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Zombera.World
{
    /// <summary>
    ///     The fingerprint entries of ONE cache generation: asset file name -> fingerprint + asset file identity.
    /// </summary>
    internal sealed class NavMeshTileFingerprintManifest
    {
        private const string FolderName = "ZomberaNavMeshTileCache";
        private const string FilePrefix = "fingerprints-";

        [Serializable]
        private sealed class Entry
        {
            public string file;
            public string fingerprint;
            public long length;
            public long lastWriteUtcTicks;
        }

        [Serializable]
        private sealed class Document
        {
            public List<Entry> entries = new();

            // c3: the outcome of the LAST pipeline pass that wrote this generation's manifest. The player-build gate
            // reads it, because a complete pass is what makes the entry list trustworthy.
            public bool lastPassComplete;
            public string lastPassUtc;
            public string lastPassSummary;
        }

        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly string _directory;
        private readonly string _path;
        private bool _saved;
        private bool _dirty;
        private bool _saveFailureLogged;
        private bool _lastPassComplete;
        private string _lastPassUtc;
        private string _lastPassSummary;

        private NavMeshTileFingerprintManifest(string directory, string path)
        {
            _directory = directory;
            _path = path;
        }

        /// <summary>True when the generation's manifest file was present and parsed.</summary>
        public bool Loaded { get; private set; }

        /// <summary>Entries this manifest holds, for the report's <c>manifest=loaded n entries</c>.</summary>
        public int Count => _entries.Count;

        /// <summary>True when this manifest carries the outcome of a pipeline pass (a c3-written manifest does).</summary>
        public bool HasLastPass => !string.IsNullOrEmpty(_lastPassUtc);

        /// <summary>True when the last pipeline pass timed out or failed a tile; false is the only trustworthy state.</summary>
        public bool LastPassComplete => _lastPassComplete;

        /// <summary>ISO-8601 UTC time of the last pass, for the gate's message.</summary>
        public string LastPassUtc => _lastPassUtc;

        /// <summary>The last pass's <c>EditorBakeReport.Describe()</c> text, for the gate's message.</summary>
        public string LastPassSummary => _lastPassSummary;

        /// <summary>
        ///     Loads one settings generation's manifest, or returns an empty (not loaded) manifest when there is none.
        /// </summary>
        /// <remarks>
        ///     Called ONCE per pipeline pass, never per tile: one read and one write per bake is the whole point.
        /// </remarks>
        public static NavMeshTileFingerprintManifest Load(int settingsHash)
        {
            var directory = ResolveDirectory();
            var path = ResolvePath(directory, settingsHash);
            var manifest = new NavMeshTileFingerprintManifest(directory, path);
            if (!File.Exists(path)) return manifest;

            try
            {
                var document = JsonUtility.FromJson<Document>(File.ReadAllText(path));
                if (document == null || document.entries == null) return manifest;

                for (var i = 0; i < document.entries.Count; i++)
                {
                    var entry = document.entries[i];
                    if (entry == null || string.IsNullOrEmpty(entry.file)) continue;
                    manifest._entries[entry.file] = entry;
                }

                manifest._lastPassComplete = document.lastPassComplete;
                manifest._lastPassUtc = document.lastPassUtc;
                manifest._lastPassSummary = document.lastPassSummary;
                manifest.Loaded = true;
            }
            catch (Exception exception)
            {
                // A truncated or hand-edited manifest is treated as absent, so every tile is a MISS and is rebuilt.
                Debug.LogWarning("[NavMeshTileFingerprint] ignoring unreadable manifest '" + path + "': " +
                                 exception.GetType().Name + ": " + exception.Message);
            }

            return manifest;
        }

        /// <summary>
        ///     True only when the entry matches this fingerprint AND the asset file still has the recorded identity.
        /// </summary>
        public bool TryHit(string assetPath, ulong fingerprint)
        {
            // A manifest that failed to parse must not serve the entries it managed to read before the failure.
            if (!Loaded) return false;

            var fileName = Path.GetFileName(assetPath);
            if (string.IsNullOrEmpty(fileName) || !_entries.TryGetValue(fileName, out var entry)) return false;

            if (!ulong.TryParse(entry.fingerprint, NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                    out var entryFingerprint))
                return false;

            var file = new FileInfo(assetPath);
            var exists = file.Exists;
            return NavMeshTileFingerprintRules.IsManifestHit(
                fingerprint, entryFingerprint, exists,
                entry.length, exists ? file.Length : -1,
                entry.lastWriteUtcTicks, exists ? file.LastWriteTimeUtc.Ticks : -1);
        }

        /// <summary>Records the identity of an asset this pass just wrote, for the fingerprint of its tile/agent.</summary>
        public void RecordWritten(string assetPath, ulong fingerprint)
        {
            var fileName = Path.GetFileName(assetPath);
            if (string.IsNullOrEmpty(fileName)) return;

            var file = new FileInfo(assetPath);
            if (!file.Exists) return;

            _entries[fileName] = new Entry
            {
                file = fileName,
                fingerprint = fingerprint.ToString("x16", CultureInfo.InvariantCulture),
                length = file.Length,
                lastWriteUtcTicks = file.LastWriteTimeUtc.Ticks
            };
            _dirty = true;
        }

        /// <summary>Drops one asset's entry, after the file itself was deleted.</summary>
        public void Forget(string assetPath)
        {
            var fileName = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(fileName) && _entries.Remove(fileName)) _dirty = true;
        }

        /// <summary>
        ///     Drops entries whose asset file no longer exists, after a generation prune or submerged-tile delete.
        /// </summary>
        /// <param name="assetDirectory">
        ///     The cache asset folder the entry file names live in (NOT this manifest's own Library folder).
        /// </param>
        public void DropMissingAssets(string assetDirectory)
        {
            if (_entries.Count == 0) return;

            var missing = new List<string>();
            foreach (var pair in _entries)
            {
                if (!File.Exists(Path.Combine(assetDirectory, pair.Key))) missing.Add(pair.Key);
            }

            for (var i = 0; i < missing.Count; i++)
            {
                _entries.Remove(missing[i]);
                _dirty = true;
            }
        }

        /// <summary>
        ///     Records how the pipeline pass that is saving this manifest ended.
        /// </summary>
        /// <remarks>
        ///     c3's player-build gate refuses to ship a cache whose LAST pass was incomplete (timed out, or failed a
        ///     tile), because the entry list then describes only part of the world. A SCOPED pass counts as complete:
        ///     the brief defines completeness by <c>!timedOut &amp;&amp; failures == 0</c>, and a scoped pass does not
        ///     regenerate tiles outside its scope. Like every other manifest write this is best-effort - a read-only
        ///     Library must not make a world build fail.
        /// </remarks>
        public void RecordPassOutcome(bool complete, string utcIso, string summary)
        {
            _lastPassComplete = complete;
            _lastPassUtc = utcIso;
            _lastPassSummary = summary;
            _dirty = true;
        }

        /// <summary>
        ///     Writes the manifest once. Later calls are no-ops unless an entry changed, so the normal end-of-pass save
        ///     and the finally's safety save cost one write, not two.
        /// </summary>
        public void Save()
        {
            if (_saved && !_dirty) return;

            try
            {
                Directory.CreateDirectory(_directory);

                var document = new Document();
                foreach (var pair in _entries) document.entries.Add(pair.Value);
                document.entries.Sort((left, right) => string.CompareOrdinal(left.file, right.file));
                document.lastPassComplete = _lastPassComplete;
                document.lastPassUtc = _lastPassUtc;
                document.lastPassSummary = _lastPassSummary;

                File.WriteAllText(_path, JsonUtility.ToJson(document, true));
                _saved = true;
                _dirty = false;
            }
            catch (Exception exception)
            {
                if (_saveFailureLogged) return;
                _saveFailureLogged = true;
                Debug.LogWarning("[NavMeshTileFingerprint] could not write manifest '" + _path +
                                 "'; this pass still bakes correctly, the next one will re-bake: " +
                                 exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string ResolveDirectory() =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library", FolderName);

        private static string ResolvePath(string directory, int settingsHash) =>
            Path.Combine(directory, FilePrefix + settingsHash.ToString("x8", CultureInfo.InvariantCulture) + ".json");
    }
}
#endif
