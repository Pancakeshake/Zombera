// Run the original seed assignments through the occupied district's duplicate index after the timed moves.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private GodotKitBuildingStreamer(SceneBuildingRec[] lots, KitAssignment[] assignments)
        {
            _recs = lots;
            _assign = assignments;
            _suppressed = new bool[lots.Length];
        }

        internal static int VerifyLotIndexCases()
        {
            static SceneBuildingRec Lot(float x, float z, float w, float d, float yaw = 0, int district = 0) =>
                new() { RectX = x - w / 2f, RectZ = z - d / 2f, W = w, D = d, YawRad = yaw, District = district };
            var lots = new[] {
                Lot(23, 0, 10, 5, 0.5f), Lot(25, 0, 10, 5, 0.5f), // later tied lot across a cell edge
                Lot(60, 0, 6, 5), Lot(61, 0, 10, 8),                 // larger later lot wins
                Lot(120, 0, 8, 8, district: 1), Lot(120, 0, 8, 8),   // commercial/residential coexist
                Lot(180, 0, 10, 8), Lot(189.5f, 0, 10, 8),          // half-metre intrusion is tolerated
                Lot(240, 0, 10, 5), Lot(247, 0, 10, 5), Lot(254, 0, 10, 5),
                Lot(-30, -30, 20, 2, 0.7854f), Lot(-26, -26, 20, 2, 0.7854f)
            };
            var assignments = new KitAssignment[lots.Length];
            Array.Fill(assignments, new KitAssignment { WidthMod = 1, DepthMod = 1, HeightMod = 1 });
            var sample = new GodotKitBuildingStreamer(lots, assignments);
            int removed = sample.BuildSpatialIndexAndDeduplicate();
            if (removed != 3) throw new InvalidOperationException($"Expected 3 duplicate lots, found {removed}.");
            for (int i = 0; i < lots.Length; i++)
            {
                bool drop = i is 1 or 2 or 9;
                var key = LotCell(lots[i].Cx, lots[i].Cz);
                bool included = sample._bldgGrid.TryGetValue(key, out var group) && group.Contains(i);
                if (sample._suppressed[i] != drop || included == drop) throw new InvalidOperationException($"Lot index mismatch for {i}.");
            }
            return lots.Length;
        }

        internal object MeasureLotIndex()
        {
            var fitted = (KitAssignment[])_assign.Clone();
            Array.Copy(_entrySource, _assign, _assign.Length);
            var milliseconds = new double[8];
            var allocated = new long[8];
            int removed = 0;
            for (int trial = -1; trial < milliseconds.Length; trial++)
            {
                Array.Clear(_suppressed);
                long start = Stopwatch.GetTimestamp();
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                removed = BuildSpatialIndexAndDeduplicate();
                if (trial < 0) continue;
                allocated[trial] = GC.GetAllocatedBytesForCurrentThread() - bytes;
                milliseconds[trial] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Copy(fitted, _assign, fitted.Length);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var keys = new List<long>(_bldgGrid.Keys);
            var hashCodes = new HashSet<int>();
            keys.Sort();
            foreach (long key in keys)
            {
                hashCodes.Add(_bldgGrid.Comparer.GetHashCode(key));
                digest.AppendData(BitConverter.GetBytes(key));
                digest.AppendData(BitConverter.GetBytes(_bldgGrid[key].Count));
                digest.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_bldgGrid[key])));
            }
            digest.AppendData(MemoryMarshal.AsBytes(_suppressed.AsSpan()));
            return new { removed, cells = keys.Count, distinctHashes = hashCodes.Count, milliseconds, allocated, hash = Convert.ToHexString(digest.GetHashAndReset()) };
        }
    }
}
