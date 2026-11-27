using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Pad-edge tests for lake shores: the outline runs on cell edges, so touching a pad is not covering its centre.</summary>
    public static partial class LakeBasinPlanner
    {
        // The outline runs on cell edges, so a vertex on a pad cell's edge floods that cell with no centre inside.
        private static int CountVerticesOnPad(Vector2[] ring, bool[] mask, LandformField field)
        {
            var count = 0;
            for (var i = 0; i < ring.Length; i++)
            {
                var x = Mathf.FloorToInt((ring[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((ring[i].y - field.OriginXZ.y) / field.CellSize);
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    continue;
                var index = z * field.Width + x;
                if (index < mask.Length && mask[index])
                    count++;
            }
            return count;
        }

        // A vertex on a pad cell's low edge only touches it: step it off rather than pull the shore 12 m from its road.
        private static bool TryStepOffEdge(ref Vector2 point, int x, int z, LandformField field)
        {
            const float Step = 0.75f;
            var edgeX = field.OriginXZ.x + x * field.CellSize;
            var edgeZ = field.OriginXZ.y + z * field.CellSize;
            var onX = point.x - edgeX < Step;
            var onZ = point.y - edgeZ < Step;
            if (onX)
                point.x = edgeX - Step;
            if (onZ)
                point.y = edgeZ - Step;
            return onX || onZ;
        }
    }
}
