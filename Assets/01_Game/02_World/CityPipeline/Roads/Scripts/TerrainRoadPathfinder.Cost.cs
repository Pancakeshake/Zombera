using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class TerrainRoadPathfinder
    {
        // R185: the cell-slope term ignores direction, so highways ran straight up hills; this
        // charges the grade along the step, letting routes follow contours under ~8%.
        // shortcut: consts, because the offline harness builds settings uninitialized, so new fields read 0;
        // promote to RoadNetworkSettings together with the live .asset values when this lands.
        private const float HighwayGradeLimit = 0.08f;
        private const float HighwayGradeWeight = 32f;

        private static float HighwayGradePenalty(TerrainRoadCostField field, int cx, int cz, int nx, int nz,
            RoadClass roadClass)
        {
            if (roadClass != RoadClass.Highway) return 0f;
            // R215: only deep-water (bridge-only) cells sit on a deck; river cells keep the ground grade.
            var fromDeck = field.IsBridgeOnly(cx, cz);
            var toDeck = field.IsBridgeOnly(nx, nz);
            if (fromDeck && toDeck) return 0f;
            if (!field.TryGetHeight(cx, cz, out var fromH) || !field.TryGetHeight(nx, nz, out var toH)) return 0f;
            var step = (cx != nx && cz != nz ? 1.4142135f : 1f) * field.CellSize;
            var rise = Mathf.Abs(toH - fromH);
            // A deck landing may drop the deck clearance for free, but not a cliff.
            if (fromDeck || toDeck)
                rise = Mathf.Max(0f, rise - Zombera.World.CityPipeline.WorldBuilder.WorldCostField.DeckClearanceMeters);
            var excess = rise / step / HighwayGradeLimit - 1f;
            return excess > 0f ? HighwayGradeWeight * step * excess * excess : 0f;
        }

        private static float Heuristic(TerrainRoadCostField field, int x, int z, int goalX, int goalZ)
        {
            var dx = Mathf.Abs(goalX - x);
            var dz = Mathf.Abs(goalZ - z);
            var steps = dx + dz + (1.4142135f - 2f) * Mathf.Min(dx, dz);
            // Scale by soft preference floor so pass-attract cells do not make h inadmissible.
            return steps * field.CellSize * field.HeuristicStepScale;
        }
    }
}
