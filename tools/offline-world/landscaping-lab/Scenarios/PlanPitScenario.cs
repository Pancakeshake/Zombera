// Scenario 8: a 10x10x2 m pit planned into 16 units and committed in pass order.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class PlanPitScenario : LabScenario
    {
        public PlanPitScenario() : base("plan-pit")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            PlacementSearch.FindPitOrigin(world, out int originX, out int originZ);
            const int side = 6;
            HeightPatch baseline = world.BuildPatch(originX, originZ, side, side);
            var target = new float[side * side];
            for (int i = 0; i < target.Length; i++) target[i] = -2f;
            JobPlan plan = JobPlanner.Build(originX, originZ, side, side, target);
            var limits = new ConstraintLimits(2f, 2f, LandscapeConstants.MaxSlopeDegrees, 2);
            result.Info("cells=" + plan.CellCount + " layers=" + plan.MaxLayers + " units=" + plan.UnitCount
                        + " maxWorkers=" + plan.MaxWorkers);

            HeightPatch current = EditEngine.Copy(baseline);
            var unitDelta = new float[side * side];
            var snapshots = new List<HeightPatch>();
            int[] perLayer = new int[plan.MaxLayers];
            int previousLayer = -1;
            bool ordered = true;
            for (int u = 0; u < plan.UnitCount; u++)
            {
                WorkUnit unit = plan.GetUnit(u);
                if (unit.Layer < previousLayer) ordered = false;
                previousLayer = unit.Layer;
                if (unit.Layer >= 0 && unit.Layer < perLayer.Length) perLayer[unit.Layer]++;
                plan.FillUnitDelta(u, unitDelta);
                EditEngine.Commit(baseline, current, unitDelta, ScenarioSupport.WeightsInside(unitDelta), null,
                                  limits, out _);
                plan.MarkDone(u);
                if (u + 1 == plan.UnitCount || plan.GetUnit(u + 1).Layer != unit.Layer)
                {
                    snapshots.Add(EditEngine.Copy(current));
                }
            }

            HeightPatch oneShot = EditEngine.Copy(baseline);
            var fullDelta = new float[side * side];
            for (int i = 0; i < fullDelta.Length; i++) fullDelta[i] = -2f;
            var fullWeights = new float[side * side];
            for (int i = 0; i < fullWeights.Length; i++) fullWeights[i] = 1f;
            EditEngine.Commit(baseline, oneShot, fullDelta, fullWeights, null, limits, out _);

            float maxDifference = 0f;
            for (int i = 0; i < current.SampleCount; i++)
            {
                maxDifference = Math.Max(maxDifference, Math.Abs(current.Metres[i] - oneShot.Metres[i]));
            }

            var total = new float[baseline.SampleCount];
            for (int i = 0; i < total.Length; i++) total[i] = current.Metres[i] - baseline.Metres[i];
            string directory = DirectoryFor(outRoot);
            FrameRenderer.WriteAll(directory, baseline, current, null, total);
            FrameRenderer.WriteSnapshots(directory, snapshots, baseline, null);

            result.Info("passes=" + snapshots.Count + " perLayer=" + string.Join("/", perLayer)
                        + " maxDiffVsOneShot=" + Num.F(maxDifference, 6));
            result.Check(plan.UnitCount == 16, "16 units");
            result.Check(plan.CellCount == 4 && plan.MaxLayers == 4, "4 cells x 4 layers");
            result.Check(ordered && All(perLayer, 4), "units emitted in pass order (4 per layer)");
            result.Check(maxDifference <= 0.001f, "committed result equals one-shot +/- 1 mm");
            return result;
        }

        private static bool All(int[] values, int expected)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] != expected) return false;
            }

            return true;
        }
    }
}
