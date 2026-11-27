using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Lake-list housekeeping: the planner's lakes plus the authored ones, minus any over a pad core.</summary>
    public static partial class HydrologySolver
    {
        private static LakeRecord[] CombineLakes(LakeRecord[] first, LakeRecord[] second)
        {
            var lakes = new List<LakeRecord>((first?.Length ?? 0) + (second?.Length ?? 0));
            if (first != null)
                lakes.AddRange(first);
            if (second != null)
                lakes.AddRange(second);
            return lakes.ToArray();
        }

        private static LakeRecord[] DropLakesOnPadCore(LakeRecord[] lakes, LandformField field, bool[] padCore)
        {
            if (lakes == null || padCore == null || field == null)
                return lakes;
            var kept = new List<LakeRecord>(lakes.Length);
            for (var i = 0; i < lakes.Length; i++)
            {
                var cells = lakes[i]?.BasinCellCentersXZ;
                var blocked = lakes[i] != null &&
                              (!lakes[i].HasOutlet || lakes[i].OutletRiverStableId == 0UL);
                if (cells != null)
                    for (var c = 0; c < cells.Length && !blocked; c++)
                    {
                        var x = Mathf.FloorToInt((cells[c].x - field.OriginXZ.x) / field.CellSize);
                        var z = Mathf.FloorToInt((cells[c].y - field.OriginXZ.y) / field.CellSize);
                        blocked = x >= 0 && z >= 0 && x < field.Width && z < field.Height &&
                                  padCore[field.Index(x, z)];
                    }

                if (!blocked)
                    kept.Add(lakes[i]);
            }

            return kept.ToArray();
        }
    }
}
