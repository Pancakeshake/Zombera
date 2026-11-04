// The named edits, built once from deterministic placements so scenarios can be replayed.
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal static class ScenarioEdits
    {
        public static EditResult Pad(WorldData world, out float slopeDegrees)
        {
            Placement placement = PlacementSearch.FindPad(world, out slopeDegrees);
            BrushShape brush = BrushShape.Rect(placement.X, placement.Z, 12f, 8f, 30f, 2f);
            HeightPatch patch = world.BuildPatchAround(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 10f);
            return EditEngine.Apply(world, patch, brush, LandscapeOp.Flatten, OpParams.FlattenAuto(),
                                    ConstraintLimits.Default(), true);
        }

        public static EditResult Trench(WorldData world)
        {
            return CorridorEdit(world, LandscapeOp.Lower, OpParams.Lower(1.5f));
        }

        public static EditResult Berm(WorldData world)
        {
            return CorridorEdit(world, LandscapeOp.Raise, OpParams.Raise(1.5f));
        }

        private static EditResult CorridorEdit(WorldData world, LandscapeOp op, in OpParams parameters)
        {
            Placement placement = PlacementSearch.FindCorridor(world, 2f, 40f);
            BrushShape brush = BrushShape.Rect(placement.X, placement.Z, 2f, 40f, placement.Yaw, 0.5f);
            HeightPatch patch = world.BuildPatchAround(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 8f);
            return EditEngine.Apply(world, patch, brush, op, parameters, ConstraintLimits.Default(), true);
        }

        public static EditResult Smooth(WorldData world)
        {
            Placement placement = PlacementSearch.FindSmooth(world, 10f);
            BrushShape brush = BrushShape.Circle(placement.X, placement.Z, 10f, 0f);
            HeightPatch patch = world.BuildPatchAround(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 12f);
            return EditEngine.Apply(world, patch, brush, LandscapeOp.Smooth, OpParams.Smooth(1f),
                                    ConstraintLimits.Default(), true);
        }
    }
}
