// One place where a brush becomes a committed edit, through the real Ops + ConstraintPipeline.
using System;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal sealed class EditResult
    {
        public HeightPatch Before;
        public HeightPatch After;
        public float[] GeometryWeights;
        public float[] EffectiveWeights;
        public float[] Committed;
        public ProtectionMask Mask;
        public VolumeResult Volume;
        public ConstraintStats Stats;
    }

    internal static class EditEngine
    {
        public static EditResult Apply(WorldData world, HeightPatch baseline, BrushShape brush,
                                       LandscapeOp op, in OpParams parameters, in ConstraintLimits limits,
                                       bool protect)
        {
            var result = new EditResult
            {
                Before = Copy(baseline),
                After = Copy(baseline),
                Mask = protect ? ProtectBuilder.Build(world, baseline) : null,
            };
            result.GeometryWeights = new float[baseline.SampleCount];
            brush.FillWeights(baseline, result.GeometryWeights);
            result.EffectiveWeights = (float[])result.GeometryWeights.Clone();
            var proposed = new float[baseline.SampleCount];
            Ops.ComputeDelta(op, parameters, result.After, result.EffectiveWeights, proposed);
            result.Committed = Commit(baseline, result.After, proposed, result.EffectiveWeights, result.Mask,
                                      limits, out ConstraintStats stats);
            result.Stats = stats;
            result.Volume = VolumeMeter.Measure(result.Committed);
            return result;
        }

        /// <summary>Commits a proposed per-sample delta through the constraint pipeline (current is updated).</summary>
        public static float[] Commit(HeightPatch baseline, HeightPatch current, float[] proposed, float[] weights,
                                     ProtectionMask mask, in ConstraintLimits limits, out ConstraintStats stats)
        {
            var committed = new float[baseline.SampleCount];
            ConstraintPipeline.Apply(baseline, current, proposed, weights, mask, limits, committed, out stats);
            for (int i = 0; i < committed.Length; i++) current.Metres[i] += committed[i];
            return committed;
        }

        public static HeightPatch Copy(HeightPatch source)
        {
            return new HeightPatch(source.OriginX, source.OriginZ, source.Width, source.Height, source.Metres);
        }

        public static int ChangedCount(float[] delta)
        {
            int count = 0;
            for (int i = 0; i < delta.Length; i++)
            {
                if (delta[i] != 0f) count++;
            }

            return count;
        }
    }
}
