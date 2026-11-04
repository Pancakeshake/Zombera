// Butchery yield rules: cooking level eases every output taken from a carcass with the same curve.
using System;
using System.Collections.Generic;
using Zombera.Characters;

namespace Zombera.Farming
{
    public sealed class ButcheryResult
    {
        private readonly ButcheryOutput[] _outputs;

        public ButcheryResult(ButcheryOutput[] outputs)
        {
            _outputs = outputs ?? Array.Empty<ButcheryOutput>();
        }

        public IReadOnlyList<ButcheryOutput> Outputs
        {
            get { return _outputs; }
        }

        public int Count
        {
            get { return _outputs.Length; }
        }
    }

    public static class ButcheryRules
    {
        public const float MinYield = 0.6f;
        public const float YieldSpan = 0.4f;

        public static int Yield(int baseQty, int cookingLevel)
        {
            if (baseQty <= 0)
            {
                return 0;
            }

            var factor = MinYield + YieldSpan * SkillProgressionCurve.Eased(cookingLevel);
            var rounded = (int)Math.Round(baseQty * (double)factor, MidpointRounding.AwayFromZero);
            return rounded < 1 ? 1 : rounded;
        }

        public static ButcheryResult For(ButcheryRow row, int cookingLevel)
        {
            if (row == null || row.Count == 0)
            {
                return new ButcheryResult(Array.Empty<ButcheryOutput>());
            }

            var outputs = new ButcheryOutput[row.Count];
            for (var i = 0; i < outputs.Length; i++)
            {
                var output = row.Outputs[i];
                outputs[i] = new ButcheryOutput(output.ItemId, Yield(output.Qty, cookingLevel));
            }

            return new ButcheryResult(outputs);
        }
    }
}
