using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // P16 R19: every arterial was the whole tree path from the core to its goal, so arterials sharing a trunk were laid
    // on top of each other for kilometres (~15% of town street length lay on another street, P10-R248).
    public sealed partial class CityZonePlan
    {
        /// <summary>The tree path to <paramref name="goal"/>, starting where it leaves the paths already taken (marked in
        /// <paramref name="used"/>) so it joins them instead of retracing them.</summary>
        private List<Vector2> BranchTo(int[] prev, int goal, bool[] used)
        {
            var cells = new List<int>();
            for (var i = goal; i >= 0; i = prev[i])
            {
                cells.Add(i);
                if (used[i])
                    break;
            }
            var points = new List<Vector2>(cells.Count);
            for (var i = cells.Count - 1; i >= 0; i--)
            {
                used[cells[i]] = true;
                points.Add(CellWorld(cells[i] % _cols, cells[i] / _cols));
            }
            return points;
        }
    }
}
