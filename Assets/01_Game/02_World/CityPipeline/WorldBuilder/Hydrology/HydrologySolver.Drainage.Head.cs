using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Drainage head trim: where a drainage river actually starts on its descent.
    public static partial class HydrologySolver
    {
        // R24: a descent from high dry ground falls down the headwall first (15-69 m per cell on seeds 1-3); that reach
        // is a dry gully the carve cannot hold, so the river starts where the ground first stays gentle.
        private const float MaxHeadSlope = 0.6f;
        private const int GentleRunSteps = 5;

        private static List<int> TrimDrainageCliffHead(LandformField field, List<int> path)
        {
            var cells = new List<Vector3>(path.Count);
            foreach (var cell in path)
            {
                var xz = field.CellCenterXZ(cell % field.Width, cell / field.Width);
                cells.Add(new Vector3(xz.x, field.WorldHeights[cell], xz.y));
            }
            var start = GentleStart(cells);
            // A short walk that is mostly headwall is a tarn's feeder (s2's 43,000 m2 hollow lake): keep it as walked.
            return start == 0 || path.Count - start < MinDrainageCourseCells ? path : path.GetRange(start, path.Count - start);
        }

        /// <summary>First index whose next steps all fall at most <see cref="MaxHeadSlope"/>; 0 when none does (left as walked).</summary>
        internal static int GentleStart(IReadOnlyList<Vector3> cells)
        {
            for (var start = 0; start < cells.Count - 2; start++)
            {
                var end = Mathf.Min(cells.Count - 1, start + GentleRunSteps);
                var gentle = true;
                for (var i = start; i < end && gentle; i++)
                    gentle = cells[i].y - cells[i + 1].y <= MaxHeadSlope * Vector2.Distance(new Vector2(cells[i].x, cells[i].z), new Vector2(cells[i + 1].x, cells[i + 1].z));
                if (gentle)
                    return start;
            }
            return 0;
        }
    }
}
