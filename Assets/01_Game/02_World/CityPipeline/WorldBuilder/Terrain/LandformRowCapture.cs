using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Samples ONE row of the landform field after each pipeline stage, so the stage that changes the
    ///     coast is identified rather than guessed at.
    ///     <para>
    ///     WHY: the compose dump proved the authored coast is correct (a 0.115-gradient beach), and the
    ///     coast re-assert proved erosion is not what destroys it (50,454 cells written back, baked terrain
    ///     unchanged). So the owner is a LATER stage. This takes the same measurement after each one and
    ///     prints them side by side - the difference between two adjacent rows is that stage's effect.
    ///     </para>
    ///     <para>
    ///     Cost when disabled is one static bool read per stage, and nothing per cell. Snapshots are capped.
    ///     </para>
    /// </summary>
    public static class LandformRowCapture
    {
        private const int MaxSnapshots = 8;
        private const int MaxColumns = 96;

        private readonly struct Snapshot
        {
            public readonly string Label;
            public readonly float[] Heights;

            public Snapshot(string label, float[] heights)
            {
                Label = label;
                Heights = heights;
            }
        }

        private static readonly List<Snapshot> _snapshots = new(MaxSnapshots);

        /// <summary>Fast-path gate. False outside a capture run.</summary>
        public static bool Enabled { get; private set; }

        /// <summary>Labels captured so far, for the run report.</summary>
        public static int SnapshotCount => _snapshots.Count;

        private static float _rowZ;
        private static float _minX;
        private static float _maxX;

        /// <summary>Arms capture. Call before the pipeline stages run.</summary>
        public static void Enable(float rowZ, float minX, float maxX)
        {
            _snapshots.Clear();
            _rowZ = rowZ;
            _minX = minX;
            _maxX = maxX;
            Enabled = true;
        }

        public static void Disable() => Enabled = false;

        /// <summary>Samples the row from <paramref name="field"/> and stores it under a label.</summary>
        public static void Capture(string label, LandformField field)
        {
            if (!Enabled || field == null || _snapshots.Count >= MaxSnapshots)
                return;

            var cell = field.CellSize;
            if (cell <= 0.01f)
                return;

            var row = Mathf.Clamp(
                Mathf.RoundToInt((_rowZ - field.OriginXZ.y) / cell), 0, Mathf.Max(0, field.Height - 1));

            var samples = new List<float>(MaxColumns);
            var x = _minX;
            while (x <= _maxX && samples.Count < MaxColumns)
            {
                var column = Mathf.Clamp(
                    Mathf.RoundToInt((x - field.OriginXZ.x) / cell), 0, Mathf.Max(0, field.Width - 1));
                samples.Add(field.WorldHeights[field.Index(column, row)]);
                x += cell;
            }

            if (samples.Count == 0)
                return;

            _snapshots.Add(new Snapshot(label, samples.ToArray()));
        }

        /// <summary>Prints every snapshot as a row, so adjacent stages can be compared column by column.</summary>
        public static string BuildReport()
        {
            var builder = new StringBuilder();
            if (_snapshots.Count == 0)
            {
                builder.AppendLine("row capture: no snapshots (disabled, or no stage captured)");
                return builder.ToString();
            }

            builder.AppendLine("row capture: rowZ=" + _rowZ.ToString("F0", CultureInfo.InvariantCulture) +
                               " x=" + _minX.ToString("F0", CultureInfo.InvariantCulture) +
                               ".." + _maxX.ToString("F0", CultureInfo.InvariantCulture) +
                               " snapshots=" + _snapshots.Count);
            builder.Append("stage".PadRight(22));
            var columns = _snapshots[0].Heights.Length;
            for (var c = 0; c < columns; c++)
                builder.Append(("c" + c).PadLeft(8));
            builder.AppendLine();

            for (var s = 0; s < _snapshots.Count; s++)
            {
                var snapshot = _snapshots[s];
                builder.Append(snapshot.Label.PadRight(22));
                for (var c = 0; c < columns; c++)
                {
                    builder.Append((c < snapshot.Heights.Length
                            ? snapshot.Heights[c].ToString("F2", CultureInfo.InvariantCulture)
                            : "n/a")
                        .PadLeft(8));
                }

                builder.AppendLine();
            }

            return builder.ToString();
        }

        /// <summary>Builds the report and clears, so a second read cannot double-report.</summary>
        public static string Drain()
        {
            var report = BuildReport();
            _snapshots.Clear();
            Enabled = false;
            return report;
        }
    }
}
