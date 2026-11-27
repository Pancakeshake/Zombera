using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Identifies the sea-connected coast cells that can terminate a route.
    internal sealed partial class RiverRouteContext
    {
        /// <summary>
        ///     The coastline frontier: a SEA-connected ocean cell with at least one land neighbour. A route ENDS
        ///     here, which is exactly the sub-cell land/ocean crossing the mouth is later resolved on.
        /// </summary>
        /// <remarks>
        ///     CONNECTIVITY IS PART OF THE PREDICATE, and it did not used to be. "Ocean cell with a land neighbour"
        ///     is satisfied by any below-sea-level puddle, so on a coastal shelf of near-sea-level noise a course
        ///     could end in the first gap between two shoals - measured on seed 1, 301 m short of open water, with
        ///     islets standing between the mouth and the sea. Flood-filling from the map edge first means a body of
        ///     water only counts as the sea if it actually reaches it.
        /// </remarks>
        private static bool[] BuildGoalMask(in RiverRouteRequest request)
        {
            var field = request.Field;
            var ocean = request.OceanMask;
            var goal = new bool[field.Width * field.Height];
            if (ocean == null || ocean.Length != goal.Length)
                return goal;

            var sea = BuildSeaMask(field, ocean);
            var mouthBounds = request.MouthBounds;
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var i = field.Index(x, z);
                    if (ocean[i] && sea[i] && HasLandNeighbour(field, ocean, x, z) &&
                        (!mouthBounds.HasValue || mouthBounds.Value.Contains(field.CellCenterXZ(x, z))))
                        goal[i] = true;
                }
            }

            return goal;
        }

        /// <summary>
        ///     Ocean cells reachable from the map edge through other ocean cells: the SEA, as opposed to every
        ///     puddle and lagoon the ocean classification also covers.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SEEDED FROM THE MAP EDGE because that is where the sea is by definition; the per-edge boundary
        ///     layout already distinguishes an ocean edge from a mountain one, and a mountain edge simply seeds
        ///     nothing.
        ///     </para>
        ///     <para>
        ///     A FLOOD FILL THAT FINDS NOTHING FALLS BACK TO THE RAW MASK rather than to an empty goal set. A map
        ///     whose sea never touches its edge - an enclosed map, or one whose ocean ring was classified a cell
        ///     inside - would otherwise have no goal at all, and every river would fail to route. The fallback
        ///     keeps the router no worse than it was on any world this logic does not understand.
        ///     </para>
        /// </remarks>
        internal static bool[] BuildSeaMask(LandformField field, bool[] ocean)
        {
            var count = field.Width * field.Height;
            var sea = new bool[count];
            if (ocean == null || ocean.Length != count)
                return sea;

            var queue = new Queue<int>(4096);
            for (var x = 0; x < field.Width; x++)
            {
                TrySeedSea(field, ocean, sea, queue, x, 0);
                TrySeedSea(field, ocean, sea, queue, x, field.Height - 1);
            }

            for (var z = 0; z < field.Height; z++)
            {
                TrySeedSea(field, ocean, sea, queue, 0, z);
                TrySeedSea(field, ocean, sea, queue, field.Width - 1, z);
            }

            if (queue.Count == 0)
            {
                System.Array.Copy(ocean, sea, count);
                return sea;
            }

            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                var x = i % field.Width;
                var z = i / field.Width;
                TrySeedSea(field, ocean, sea, queue, x - 1, z);
                TrySeedSea(field, ocean, sea, queue, x + 1, z);
                TrySeedSea(field, ocean, sea, queue, x, z - 1);
                TrySeedSea(field, ocean, sea, queue, x, z + 1);
            }

            return sea;
        }

        private static void TrySeedSea(
            LandformField field, bool[] ocean, bool[] sea, Queue<int> queue, int x, int z)
        {
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return;
            var i = field.Index(x, z);
            if (sea[i] || !ocean[i])
                return;
            sea[i] = true;
            queue.Enqueue(i);
        }

        private static bool HasLandNeighbour(LandformField field, bool[] ocean, int x, int z)
        {
            if (x > 0 && !ocean[field.Index(x - 1, z)]) return true;
            if (x < field.Width - 1 && !ocean[field.Index(x + 1, z)]) return true;
            if (z > 0 && !ocean[field.Index(x, z - 1)]) return true;
            if (z < field.Height - 1 && !ocean[field.Index(x, z + 1)]) return true;
            return false;
        }

    }
}
