using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Re-asserts the AUTHORED ocean coast core after thermal erosion has eaten it.
    ///     <para>
    ///     WHY: measured on seed 1, <c>ApplyCoastsAndBarriers</c> produces a correct gentle beach
    ///     (0.29 m at the waterline rising to 16.87 m over 144 m, gradient ~0.115 - exactly the authored
    ///     bands). <c>ThermalErosionSolver.Apply</c> then removes a wedge that grows seaward (-0.5 m at the
    ///     top of the band, -7.3 m at the shore), pins the whole band flat at sea - 0.23 m and pushes the
    ///     shoreline ~65 m inland, so the visible beach becomes a ~26-degree ramp instead of the authored
    ///     5-degree one.
    ///     </para>
    ///     <para>
    ///     Erosion still shapes everything inland, but the coast core is authored data and erosion does
    ///     not get to overwrite it. Only cells where the ocean blend gate is
    ///     fully open (warped distance inside the coast strip) are recorded, so the inland falloff grade
    ///     stays eroded.
    ///     </para>
    ///     <para>
    ///     Hard-capped, and a no-op unless <see cref="Begin"/> armed it, so it cannot leak across runs.
    ///     </para>
    /// </summary>
    public static class LandformOceanCoastAssertion
    {
        /// <summary>Ceiling on recorded cells; a 12 km map's coast core is well under this.</summary>
        private const int MaxSamples = 400000;

        private readonly struct Sample
        {
            public readonly float X;
            public readonly float Z;
            public readonly float Height;

            public Sample(float x, float z, float height)
            {
                X = x;
                Z = z;
                Height = height;
            }
        }

        private static readonly List<Sample> _samples = new(4096);

        /// <summary>
        ///     THE COMPOSE RUNS IN Parallel.For (LandformGenerator.cs:149), so every mutation here must be
        ///     gated. An unguarded <c>List.Add</c> from many threads corrupted the list's backing array and
        ///     failed the whole build with "capacity was less than the current size".
        /// </summary>
        private static readonly object Gate = new();

        /// <summary>True between <see cref="Begin"/> and <see cref="Apply"/>.</summary>
        public static bool Armed { get; private set; }

        /// <summary>Cells written by the most recent <see cref="Apply"/>, or -1 when it never ran.</summary>
        public static int LastApplied { get; private set; } = -1;

        /// <summary>
        ///     Cells the most recent <see cref="Apply"/> deliberately left alone because they carry the river's sea
        ///     connection, or -1 when it never ran.
        /// </summary>
        public static int LastSkipped { get; private set; } = -1;

        /// <summary>Cells captured by the most recent <see cref="Begin"/>/<see cref="Record"/> pair.</summary>
        public static int LastRecorded { get; private set; } = -1;

        /// <summary>Stage passes that have re-asserted the coast, reset by <see cref="Begin"/>.</summary>
        private static int _applyCount;

        /// <summary>Cells recorded for re-assertion in the current run.</summary>
        public static int RecordedCount
        {
            get
            {
                lock (Gate)
                    return _samples.Count;
            }
        }

        /// <summary>Starts a fresh capture. Call before the landform compose.</summary>
        public static void Begin()
        {
            lock (Gate)
                _samples.Clear();
            CoastalTerrainUtility.BeginRun();
            _applyCount = 0;
            LastRecorded = 0;
            LastApplied = -1;
            LastSkipped = -1;
            Armed = true;
        }

        /// <summary>Called per coast-core cell by the compose. Ignored unless armed or once capped.</summary>
        public static void Record(float worldX, float worldZ, float height)
        {
            if (!Armed)
                return;

            lock (Gate)
            {
                if (_samples.Count >= MaxSamples)
                    return;
                _samples.Add(new Sample(worldX, worldZ, height));
            }
        }

        /// <summary>
        ///     Stops recording once the compose is done. The captured samples are KEPT, because more than one
        ///     later stage destroys the coast and each has to re-assert it.
        /// </summary>
        public static void EndCapture() => Armed = false;

        /// <summary>
        ///     Overwrites the recorded cells with their pre-erosion authored heights. Repeatable: every later
        ///     stage that digs the coast calls it. Returns how many cells were written (0 when nothing was
        ///     captured).
        /// </summary>
        /// <param name="keepOpenMask">
        ///     Cells this assertion must NOT touch, indexed like <paramref name="field" />, or null for none.
        ///     <para>
        ///     NEEDED BECAUSE THIS WRITE IS UNCONDITIONAL. The authored coast is re-asserted over whatever is
        ///     there, which is the point - but the carve puts the river's SEA CONNECTION there too, and stamping
        ///     the beach back over it walls the river off from the ocean it just reached. Measured on seed 1: the
        ///     terminal ocean-overlap control's cell read 7.21 m above sea level while the plan recorded 0.25 m of
        ///     ocean depth there, because the carve had dug it and this had put the beach back.
        ///     </para>
        /// </param>
        public static int Apply(LandformField field, bool[] keepOpenMask = null)
        {
            List<Sample> samples;
            lock (Gate)
            {
                // KEPT, not cleared: the authored coast is destroyed by CarveWaterFeatures, not only by
                // erosion, so the same capture has to survive into every later stage. Begin() is what
                // resets it, once per run.
                samples = new List<Sample>(_samples);
            }

            if (field == null)
            {
                LastApplied = 0;
                return 0;
            }

            // First pass is the erosion re-assert, second is the carve re-assert after hydrology.
            _applyCount++;
            if (samples.Count == 0)
            {
                if (_applyCount >= 2)
                    ApplyCoastRepair(field);
                LastApplied = 0;
                return 0;
            }

            LastRecorded = samples.Count;

            var heights = field.WorldHeights;
            var origin = field.OriginXZ;
            var cellSize = field.CellSize;
            var applied = 0;
            var skipped = 0;
            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                var x = Mathf.FloorToInt((sample.X - origin.x) / cellSize);
                var z = Mathf.FloorToInt((sample.Z - origin.y) / cellSize);
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    continue;

                var index = field.Index(x, z);
                if (index < 0 || index >= heights.Length)
                    continue;

                if (keepOpenMask != null && index < keepOpenMask.Length && keepOpenMask[index])
                {
                    skipped++;
                    continue;
                }

                heights[index] = sample.Height;
                applied++;
            }

            LastApplied = applied;
            LastSkipped = skipped;
            if (_applyCount >= 2)
                ApplyCoastRepair(field);
            return applied;
        }

        /// <summary>
        ///     Runs after the carve assertion, i.e. after hydrology has already seen the islets. Sinking
        ///     them before the solve changed the ocean mask and broke a road edge on seed 5.
        /// </summary>
        private static void ApplyCoastRepair(LandformField field)
        {
            CoastalTerrainUtility.RemoveSpeckIslets(field);
            WorldFeatureExport.Write("w6_islets", CoastalTerrainUtility.BuildJson());
        }
    }
}
