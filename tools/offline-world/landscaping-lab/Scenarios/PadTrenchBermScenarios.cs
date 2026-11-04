// Scenarios 1-3: pad flatten, trench, berm.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class PadFlattenScenario : LabScenario
    {
        public const float RatioLimit = 0.35f;

        public PadFlattenScenario() : base("pad-flatten")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            EditResult edit = ScenarioEdits.Pad(world, out float slope);
            float target = Ops.AutoFlattenTarget(edit.Before, edit.GeometryWeights);
            float deviation = ScenarioSupport.MaxCoreDeviation(edit.After, edit.GeometryWeights, target);
            float tolerance = 0.001f + LandscapingSkill.FlattenSigma(0.5f);
            int core = ScenarioSupport.CoreCount(edit.GeometryWeights);
            float cut = edit.Volume.CutM3;
            float fill = edit.Volume.FillM3;
            float ratio = Math.Max(cut, fill) > 0f ? Math.Abs(cut - fill) / Math.Max(cut, fill) : 0f;

            FrameRenderer.WriteAll(DirectoryFor(outRoot), edit.Before, edit.After, edit.Mask, edit.Committed);
            result.Info("cut=" + Num.F(cut) + " fill=" + Num.F(fill) + " ratio=" + Num.F(ratio)
                        + " coreDev=" + Num.F(deviation, 4) + " tol=" + Num.F(tolerance, 4)
                        + " slopeDeg=" + Num.F(slope, 1) + " core=" + core);
            List<int> lots = ScenarioSupport.LotsTouched(world, edit.Before, edit.GeometryWeights, 12);
            result.Info(ScenarioSupport.LotsText(lots, LotsTotal(world, edit)));
            result.Check(core >= 8, "core samples >= 8");
            result.Check(deviation <= tolerance, "core flat within 1 mm + sigma(0.5)");
            result.Check(ratio <= RatioLimit, "cut/fill imbalance <= " + Num.F(RatioLimit, 2));
            result.Check(slope >= 2f, "placed on sloped ground (>2 deg)");
            result.Check(ScenarioSupport.MaskZeroUnderWeights(edit.Mask, edit.GeometryWeights, 0.999f),
                         "pad core is unprotected");
            return result;
        }

        private static int LotsTotal(WorldData world, EditResult edit)
        {
            return ScenarioSupport.LotsTouched(world, edit.Before, edit.GeometryWeights, int.MaxValue).Count;
        }
    }

    internal sealed class TrenchScenario : LabScenario
    {
        private readonly bool _control;

        public TrenchScenario(string name, bool expectFail, bool control) : base(name, expectFail)
        {
            _control = control;
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            EditResult edit = ScenarioEdits.Trench(world);
            string directory = DirectoryFor(outRoot);
            FrameRenderer.WriteAll(directory, edit.Before, edit.After, edit.Mask, edit.Committed);
            if (_control)
            {
                result.Info("measured cut=" + Num.F(edit.Volume.CutM3) + " fill=" + Num.F(edit.Volume.FillM3));
                result.Check(edit.Volume.FillM3 > 0f, "control expects trench fill > 0 (deliberately wrong)");
                return result;
            }

            float cut = edit.Volume.CutM3;
            float fill = edit.Volume.FillM3;
            float maxSlope = ScenarioSupport.MaxSlopeDegrees(edit.After);
            result.Info("cut=" + Num.F(cut) + " fill=" + Num.F(fill) + " maxSlope=" + Num.F(maxSlope, 2)
                        + " core=" + ScenarioSupport.CoreCount(edit.GeometryWeights));
            List<int> lots = ScenarioSupport.LotsTouched(world, edit.Before, edit.GeometryWeights, 12);
            result.Info(ScenarioSupport.LotsText(lots, ScenarioSupport.LotsTouched(world, edit.Before,
                edit.GeometryWeights, int.MaxValue).Count));
            result.Check(Math.Abs(cut - 120f) <= 120f * 0.15f, "cut 120 m3 +/-15%");
            result.Check(fill <= 1e-3f, "fill == 0");
            result.Check(maxSlope <= 40.1f, "max slope <= 40.1 deg");
            result.Check(ScenarioSupport.MaskZeroUnderWeights(edit.Mask, edit.GeometryWeights, 0f),
                         "trench crosses no street (mask zero)");
            return result;
        }
    }

    internal sealed class BermScenario : LabScenario
    {
        public BermScenario() : base("berm")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            EditResult edit = ScenarioEdits.Berm(world);
            FrameRenderer.WriteAll(DirectoryFor(outRoot), edit.Before, edit.After, edit.Mask, edit.Committed);
            float cut = edit.Volume.CutM3;
            float fill = edit.Volume.FillM3;
            int units = YieldModel.RaiseDirtUnits(fill);
            int expectedUnits = (int)Math.Round(fill * LandscapeConstants.DirtUnitsPerCubicMeter,
                                                MidpointRounding.AwayFromZero);
            result.Info("cut=" + Num.F(cut) + " fill=" + Num.F(fill) + " dirtUnits=" + units
                        + " fill*10=" + expectedUnits);
            List<int> lots = ScenarioSupport.LotsTouched(world, edit.Before, edit.GeometryWeights, 12);
            result.Info(ScenarioSupport.LotsText(lots, ScenarioSupport.LotsTouched(world, edit.Before,
                edit.GeometryWeights, int.MaxValue).Count));
            result.Check(Math.Abs(fill - 120f) <= 120f * 0.15f, "fill 120 m3 +/-15%");
            result.Check(cut <= 1e-3f, "cut == 0");
            result.Check(units == expectedUnits, "YieldModel dirt units == fill*10");
            return result;
        }
    }
}
