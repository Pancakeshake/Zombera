// Scenarios 6-7: protected road refusal and the cumulative depth clamp.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class ProtectRoadScenario : LabScenario
    {
        public ProtectRoadScenario() : base("protect-road")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            Placement placement = PlacementSearch.FindStreetPoint(world);
            BrushShape brush = BrushShape.Circle(placement.X, placement.Z, 20f, 0f);
            HeightPatch patch = world.BuildPatchAround(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 10f);
            EditResult edit = EditEngine.Apply(world, patch, brush, LandscapeOp.Lower, OpParams.Lower(1.5f),
                                               ConstraintLimits.Default(), true);
            FrameRenderer.WriteAll(DirectoryFor(outRoot), edit.Before, edit.After, edit.Mask, edit.Committed);

            int protectedSamples = 0;
            int protectedChanged = 0;
            int freeChanged = 0;
            for (int i = 0; i < edit.Committed.Length; i++)
            {
                float blend = edit.Mask.GetBlend(i);
                if (blend >= 1f - 1e-6f)
                {
                    protectedSamples++;
                    if (edit.Committed[i] != 0f) protectedChanged++;
                }
                else if (blend <= 0f && edit.Committed[i] != 0f)
                {
                    freeChanged++;
                }
            }

            List<int> lots = ScenarioSupport.LotsTouched(world, edit.Before, edit.GeometryWeights, 12);
            result.Info("centre=(" + Num.F(placement.X, 1) + "," + Num.F(placement.Z, 1) + ")"
                        + " protected=" + protectedSamples + " protectedChanged=" + protectedChanged
                        + " freeChanged=" + freeChanged);
            result.Info(ScenarioSupport.LotsText(lots, ScenarioSupport.LotsTouched(world, edit.Before,
                edit.GeometryWeights, int.MaxValue).Count));
            result.Check(protectedSamples > 0, "street/building/water samples are protected");
            result.Check(protectedChanged == 0, "every protected sample delta == 0");
            result.Check(freeChanged > 0, "some unprotected sample changed");
            return result;
        }
    }

    internal sealed class DepthClampScenario : LabScenario
    {
        public DepthClampScenario() : base("depth-clamp")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            PlacementSearch.FindDepthPatch(world, 9, out int originX, out int originZ);
            HeightPatch baseline = world.BuildPatch(originX, originZ, 9, 9);
            HeightPatch current = EditEngine.Copy(baseline);
            var limits = new ConstraintLimits(LandscapingSkill.MaxDepth(0f), LandscapingSkill.MaxHeight(0f));
            var weights = new float[baseline.SampleCount];
            for (int i = 0; i < weights.Length; i++) weights[i] = 1f;
            var proposed = new float[baseline.SampleCount];
            for (int pass = 0; pass < 3; pass++)
            {
                Ops.ComputeDelta(LandscapeOp.Lower, OpParams.Lower(1.5f), current,
                                 (float[])weights.Clone(), proposed);
                EditEngine.Commit(baseline, current, proposed, (float[])weights.Clone(), null, limits, out _);
            }

            float minDelta = float.MaxValue;
            float maxDelta = float.MinValue;
            for (int i = 0; i < current.SampleCount; i++)
            {
                float delta = current.Metres[i] - baseline.Metres[i];
                if (delta < minDelta) minDelta = delta;
                if (delta > maxDelta) maxDelta = delta;
            }

            var committed = new float[baseline.SampleCount];
            for (int i = 0; i < committed.Length; i++) committed[i] = current.Metres[i] - baseline.Metres[i];
            FrameRenderer.WriteAll(DirectoryFor(outRoot), baseline, current, null, committed);
            result.Info("minDelta=" + Num.F(minDelta, 6) + " maxDelta=" + Num.F(maxDelta, 6)
                        + " maxDepth=" + Num.F(limits.MaxDepth, 3));
            result.Check(Math.Abs(minDelta + 2f) <= 1e-6f, "min(baseline+delta) == baseline - 2.000");
            result.Check(Math.Abs(maxDelta + 2f) <= 1e-6f, "every core sample clamped at -2.000");
            return result;
        }
    }
}
