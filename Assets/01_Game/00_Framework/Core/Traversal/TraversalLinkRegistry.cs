// Traversal link registry: a 32 m spatial hash over A/B edge segments; lookups allocate nothing.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Traversal
{
    /// <summary>One registered crossing, keyed by the OffMeshLink key.</summary>
    public struct TraversalLinkRecord
    {
        public long Key;
        public TraversalKind Kind;
        public FenceMaterial Material;
        public Vector3 A;
        public Vector3 B;
        public float Width;
        public float Height;
    }

    /// <summary>Maps a start/end pair to a traversal record, direction-agnostic, with a 0.5 m edge tolerance.</summary>
    public sealed class TraversalLinkRegistry
    {
        private const float CellSize = 32f;
        private const float EdgeTolerance = 0.5f;
        private const float EdgeSampleStride = 8f;

        private readonly Dictionary<long, TraversalLinkRecord> _records = new();
        private readonly Dictionary<long, List<long>> _cells = new();

        public int Count => _records.Count;

        /// <summary>Total key entries held by every cell; zero after every registered key is removed.</summary>
        public int CellEntryCount
        {
            get
            {
                var total = 0;
                foreach (var pair in _cells)
                {
                    total += pair.Value.Count;
                }

                return total;
            }
        }

        /// <summary>Registers or replaces a link; the A and B edges are indexed into their grid cells.</summary>
        public void Add(in TraversalLinkRecord record)
        {
            Remove(record.Key);
            _records[record.Key] = record;
            IndexEdge(record, record.A);
            IndexEdge(record, record.B);
        }

        /// <summary>
        ///     Removes a link by key and takes that key out of every cell it was indexed in. Scans the
        ///     cell map in place - no per-lookup allocation, no per-key cell list to maintain.
        /// </summary>
        public bool Remove(long key)
        {
            if (!_records.Remove(key))
            {
                return false;
            }

            foreach (var pair in _cells)
            {
                var keys = pair.Value;
                for (var i = keys.Count - 1; i >= 0; i--)
                {
                    if (keys[i] == key)
                    {
                        keys.RemoveAt(i);
                    }
                }
            }

            return true;
        }

        public void Clear()
        {
            _records.Clear();
            _cells.Clear();
        }

        /// <summary>
        ///     Finds a link whose A edge contains <paramref name="startPos"/> and B edge contains
        ///     <paramref name="endPos"/>, or the reverse. Allocates nothing.
        /// </summary>
        public bool TryFind(Vector3 startPos, Vector3 endPos, out TraversalLinkRecord record)
        {
            var startCellX = CellOf(startPos.x);
            var startCellZ = CellOf(startPos.z);
            for (var x = startCellX - 1; x <= startCellX + 1; x++)
            {
                for (var z = startCellZ - 1; z <= startCellZ + 1; z++)
                {
                    if (!_cells.TryGetValue(CellKey(x, z), out var keys))
                    {
                        continue;
                    }

                    for (var i = 0; i < keys.Count; i++)
                    {
                        var key = keys[i];
                        if (!_records.TryGetValue(key, out var candidate))
                        {
                            continue;
                        }

                        if (Matches(in candidate, startPos, endPos))
                        {
                            record = candidate;
                            return true;
                        }
                    }
                }
            }

            record = default;
            return false;
        }

        private static bool Matches(in TraversalLinkRecord record, Vector3 startPos, Vector3 endPos)
        {
            var direction = Planar(record.B - record.A);
            var length = direction.magnitude;
            var edge = length < 1e-5f
                ? new Vector3(1f, 0f, 0f)
                : new Vector3(-direction.z / length, 0f, direction.x / length);
            var halfWidth = record.Width * 0.5f;

            return (NearEdge(startPos, record.A, edge, halfWidth) && NearEdge(endPos, record.B, edge, halfWidth))
                || (NearEdge(startPos, record.B, edge, halfWidth) && NearEdge(endPos, record.A, edge, halfWidth));
        }

        private static bool NearEdge(Vector3 point, Vector3 centre, Vector3 edge, float halfWidth)
        {
            var offsetX = point.x - centre.x;
            var offsetZ = point.z - centre.z;
            var along = (offsetX * edge.x) + (offsetZ * edge.z);
            if (along < -halfWidth) along = -halfWidth;
            else if (along > halfWidth) along = halfWidth;

            var remainingX = offsetX - (edge.x * along);
            var remainingZ = offsetZ - (edge.z * along);
            var distanceSquared = (remainingX * remainingX) + (remainingZ * remainingZ);
            return distanceSquared <= EdgeTolerance * EdgeTolerance;
        }

        private void IndexEdge(in TraversalLinkRecord record, Vector3 centre)
        {
            var direction = Planar(record.B - record.A);
            var length = direction.magnitude;
            var edge = length < 1e-5f
                ? new Vector3(1f, 0f, 0f)
                : new Vector3(-direction.z / length, 0f, direction.x / length);
            var halfWidth = record.Width * 0.5f;
            var samples = Mathf.Max(1, Mathf.CeilToInt((halfWidth * 2f) / EdgeSampleStride));

            for (var i = 0; i <= samples; i++)
            {
                var t = -halfWidth + ((halfWidth * 2f) * i / samples);
                var point = centre + (edge * t);
                var cellKey = CellKey(CellOf(point.x), CellOf(point.z));
                if (!_cells.TryGetValue(cellKey, out var keys))
                {
                    keys = new List<long>(4);
                    _cells[cellKey] = keys;
                }

                if (!keys.Contains(record.Key))
                {
                    keys.Add(record.Key);
                }
            }
        }

        private static int CellOf(float coordinate)
        {
            return Mathf.FloorToInt(coordinate / CellSize);
        }

        private static long CellKey(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        private static Vector3 Planar(Vector3 value)
        {
            return new Vector3(value.x, 0f, value.z);
        }
    }
}
