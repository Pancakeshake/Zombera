// WorldCacheFastMemo.cs — Lane L12 shared zero-churn source-file hash memoizer and bounded LRU
// in-memory fast-hit cache for WorldCache/* disk caches. Preserves bit-identical SHA-256 fingerprints
// while eliminating redundant .cs disk reads/CRLF allocations and guaranteeing < 1 ms repeat cache hits.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Zombera.GodotSpike
{
    internal static class WorldCacheFastMemo
    {
        private readonly struct SourceEntry
        {
            public readonly long Length;
            public readonly long WriteTicks;
            public readonly string NormalizedText;
            public readonly byte[] NormalizedUtf8;

            public SourceEntry(long length, long writeTicks, string text, byte[] utf8)
            {
                Length = length;
                WriteTicks = writeTicks;
                NormalizedText = text;
                NormalizedUtf8 = utf8;
            }
        }

        private static readonly object SourceLock = new();
        private static readonly Dictionary<string, SourceEntry> SourceCache = new(StringComparer.OrdinalIgnoreCase);

        public static string GetNormalizedText(string path) => TryGetSourceEntry(path, out var entry) ? entry.NormalizedText : null;

        public static bool AppendNormalizedFile(IncrementalHash sha, string headerUtf8, string path)
        {
            if (!TryGetSourceEntry(path, out var entry)) return false;
            if (!string.IsNullOrEmpty(headerUtf8))
                sha.AppendData(Encoding.UTF8.GetBytes(headerUtf8));
            sha.AppendData(entry.NormalizedUtf8);
            return true;
        }

        private static bool TryGetSourceEntry(string path, out SourceEntry entry)
        {
            entry = default;
            if (string.IsNullOrWhiteSpace(path)) return false;
            var fi = new FileInfo(path);
            if (!fi.Exists) return false;
            var len = fi.Length;
            var ticks = fi.LastWriteTimeUtc.Ticks;

            lock (SourceLock)
            {
                if (SourceCache.TryGetValue(path, out var cached) && cached.Length == len && cached.WriteTicks == ticks)
                {
                    entry = cached;
                    return true;
                }
            }

            var normText = File.ReadAllText(path).Replace("\r\n", "\n");
            var normBytes = Encoding.UTF8.GetBytes(normText);
            entry = new SourceEntry(len, ticks, normText, normBytes);
            lock (SourceLock)
            {
                if (SourceCache.Count > 128) SourceCache.Clear();
                SourceCache[path] = entry;
            }
            return true;
        }
    }

    internal sealed class FastDiskHitCache<T> where T : class
    {
        private sealed class Entry
        {
            public string Path;
            public string Fingerprint;
            public long FileLen;
            public long WriteTicks;
            public long FileBytes;
            public T Payload;
            public long UseSeq;
        }

        private readonly object _gate = new();
        private readonly List<Entry> _entries;
        private readonly int _maxEntries;
        private long _seq;

        public FastDiskHitCache(int maxEntries = 4)
        {
            _maxEntries = Math.Max(1, maxEntries);
            _entries = new List<Entry>(_maxEntries);
        }

        public bool TryGet(string path, string fingerprint, out T payload, out long fileBytes)
        {
            payload = null;
            fileBytes = 0;
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(fingerprint)) return false;
            var fi = new FileInfo(path);
            if (!fi.Exists) { Invalidate(path); return false; }

            var len = fi.Length;
            var ticks = fi.LastWriteTimeUtc.Ticks;
            lock (_gate)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var e = _entries[i];
                    if (!string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (e.FileLen == len && e.WriteTicks == ticks && string.Equals(e.Fingerprint, fingerprint, StringComparison.Ordinal))
                    {
                        e.UseSeq = ++_seq;
                        payload = e.Payload;
                        fileBytes = e.FileBytes;
                        return true;
                    }
                    _entries.RemoveAt(i);
                    return false;
                }
            }
            return false;
        }

        public void Put(string path, string fingerprint, long fileBytes, T payload)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(fingerprint) || payload == null) return;
            var fi = new FileInfo(path);
            if (!fi.Exists) return;

            var len = fi.Length;
            var ticks = fi.LastWriteTimeUtc.Ticks;
            lock (_gate)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (!string.Equals(_entries[i].Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                    _entries[i].Fingerprint = fingerprint;
                    _entries[i].FileLen = len;
                    _entries[i].WriteTicks = ticks;
                    _entries[i].FileBytes = fileBytes;
                    _entries[i].Payload = payload;
                    _entries[i].UseSeq = ++_seq;
                    return;
                }

                if (_entries.Count >= _maxEntries) EvictOldestLocked();
                _entries.Add(new Entry
                {
                    Path = path,
                    Fingerprint = fingerprint,
                    FileLen = len,
                    WriteTicks = ticks,
                    FileBytes = fileBytes,
                    Payload = payload,
                    UseSeq = ++_seq
                });
            }
        }

        public void Invalidate(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            lock (_gate)
            {
                for (var i = _entries.Count - 1; i >= 0; i--)
                    if (string.Equals(_entries[i].Path, path, StringComparison.OrdinalIgnoreCase))
                        _entries.RemoveAt(i);
            }
        }

        private void EvictOldestLocked()
        {
            var oldestIdx = 0;
            var oldestSeq = long.MaxValue;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].UseSeq < oldestSeq)
                {
                    oldestSeq = _entries[i].UseSeq;
                    oldestIdx = i;
                }
            }
            if (_entries.Count > 0) _entries.RemoveAt(oldestIdx);
        }
    }
}
