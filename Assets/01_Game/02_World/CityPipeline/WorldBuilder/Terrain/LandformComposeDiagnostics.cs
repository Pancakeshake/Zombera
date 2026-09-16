using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Opt-in capture of the landform compose intermediates for ONE row of the map.
    ///     <para>
    ///     WHY: reconstructing the coast algebra from outside the build kept producing plausible sweeps
    ///     that did not match the baked terrain, which cost several wrong diagnoses. Publishing from inside
    ///     the build is the only reliable way to see what the generator actually computed. The same move
    ///     found the live landform seed in one run after two failures at reconstructing it.
    ///     </para>
    ///     <para>
    ///     Cost when disabled is a single static bool read per cell, and no allocation. Captured rows are
    ///     hard-capped, so enabling it can never run away.
    ///     </para>
    /// </summary>
    public static class LandformComposeDiagnostics
    {
        /// <summary>One captured cell. Value type so the capture list allocates once, up front.</summary>
        public readonly struct Entry
        {
            public readonly float WorldX;
            public readonly float WorldZ;
            public readonly float Raw;
            public readonly float LandMask;
            public readonly float StraightEdgeDistance;
            public readonly float WarpedEdgeDistance;
            public readonly float CoastApplied;
            public readonly float Final;

            public Entry(
                float worldX, float worldZ, float raw, float landMask,
                float straightEdgeDistance, float warpedEdgeDistance,
                float coastApplied, float final)
            {
                WorldX = worldX;
                WorldZ = worldZ;
                Raw = raw;
                LandMask = landMask;
                StraightEdgeDistance = straightEdgeDistance;
                WarpedEdgeDistance = warpedEdgeDistance;
                CoastApplied = coastApplied;
                Final = final;
            }
        }

        private const int MaxEntries = 256;

        /// <summary>Fast-path gate. False outside a capture.</summary>
        public static bool Enabled { get; private set; }

        private static readonly List<Entry> _entries = new(MaxEntries);

        /// <summary>
        ///     The compose runs in Parallel.For (LandformGenerator.cs:149). Only cells inside the armed row
        ///     take this lock - a few dozen - so it is free, and it keeps the entry list sound.
        /// </summary>
        private static readonly object Gate = new();
        private static float _rowZ;
        private static float _rowTolerance;
        private static float _minX;
        private static float _maxX;
        private static int _dropped;

        /// <summary>Arms capture for cells within <paramref name="rowToleranceMeters"/> of the row.</summary>
        /// <remarks>
        ///     The tolerance must exceed the landform FIELD cell size, not the heightmap resolution: the
        ///     compose runs on 16 m cells (WorldPlan.CellSizeMeters), so a 1 m window captures nothing at
        ///     all - measured, captured=0.
        /// </remarks>
        public static void Begin(float rowZ, float minX, float maxX, float rowToleranceMeters = 12f)
        {
            _entries.Clear();
            _dropped = 0;
            _rowZ = rowZ;
            _minX = minX;
            _maxX = maxX;
            _rowTolerance = Mathf.Max(0.05f, rowToleranceMeters);
            Enabled = true;
        }

        public static void End() => Enabled = false;

        /// <summary>Called once per composed cell. Early-outs immediately when not capturing.</summary>
        public static void TryRecord(
            float worldX, float worldZ, float raw, float landMask,
            float straightEdgeDistance, float warpedEdgeDistance,
            float coastApplied, float final)
        {
            if (!Enabled)
                return;

            if (worldX < _minX || worldX > _maxX || Mathf.Abs(worldZ - _rowZ) > _rowTolerance)
                return;

            lock (Gate)
            {
                if (_entries.Count >= MaxEntries)
                {
                    _dropped++;
                    return;
                }

                _entries.Add(new Entry(
                    worldX, worldZ, raw, landMask,
                    straightEdgeDistance, warpedEdgeDistance, coastApplied, final));
            }
        }

        /// <summary>Formats the capture and clears it, so a second drain cannot double-report.</summary>
        public static string Drain()
        {
            lock (Gate)
                return DrainLocked();
        }

        private static string DrainLocked()
        {
            var builder = new StringBuilder();
            builder.AppendLine("captured=" + _entries.Count + " rowZ=" +
                               _rowZ.ToString("F0", CultureInfo.InvariantCulture) +
                               " xWindow=" + _minX.ToString("F0", CultureInfo.InvariantCulture) +
                               ".." + _maxX.ToString("F0", CultureInfo.InvariantCulture) +
                               (_dropped > 0 ? " dropped=" + _dropped : string.Empty));
            if (_entries.Count == 0)
            {
                Enabled = false;
                return builder.ToString();
            }

            _entries.Sort(static (a, b) =>
                a.WorldZ.Equals(b.WorldZ) ? a.WorldX.CompareTo(b.WorldX) : a.WorldZ.CompareTo(b.WorldZ));

            builder.AppendLine("     x      z     raw  mask  straight  warped  coastApplied    final");
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                builder.AppendLine(
                    e.WorldX.ToString("F1", CultureInfo.InvariantCulture).PadLeft(7) +
                    e.WorldZ.ToString("F0", CultureInfo.InvariantCulture).PadLeft(7) +
                    e.Raw.ToString("F2", CultureInfo.InvariantCulture).PadLeft(8) +
                    e.LandMask.ToString("F2", CultureInfo.InvariantCulture).PadLeft(6) +
                    e.StraightEdgeDistance.ToString("F0", CultureInfo.InvariantCulture).PadLeft(10) +
                    e.WarpedEdgeDistance.ToString("F0", CultureInfo.InvariantCulture).PadLeft(8) +
                    e.CoastApplied.ToString("F2", CultureInfo.InvariantCulture).PadLeft(14) +
                    e.Final.ToString("F2", CultureInfo.InvariantCulture).PadLeft(9));
            }

            _entries.Clear();
            Enabled = false;
            return builder.ToString();
        }
    }
}
