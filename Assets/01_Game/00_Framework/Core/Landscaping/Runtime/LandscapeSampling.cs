// Shared brush -> sample-rect -> target-delta maths. The order validator, the job
// builder and the commit path all use this so the planned volume, the committed
// slices and the lattice snap can never drift apart.
using System;

namespace Zombera.Landscaping
{
    internal static class LandscapeSampling
    {
        public static void GetSampleRect(BrushShape brush, out int x0, out int z0, out int width,
                                         out int height)
        {
            x0 = WorldSampleGrid.SampleFromMetres(brush.MinX);
            z0 = WorldSampleGrid.SampleFromMetres(brush.MinZ);
            int maxX = WorldSampleGrid.NearestSampleFromMetres(brush.MaxX);
            int maxZ = WorldSampleGrid.NearestSampleFromMetres(brush.MaxZ);
            width = maxX - x0 + 1;
            height = maxZ - z0 + 1;
            if (width < 1)
            {
                width = 1;
            }

            if (height < 1)
            {
                height = 1;
            }
        }

        public static float Area(BrushShape brush)
        {
            if (brush.Kind == BrushKind.Circle)
            {
                return (float)(Math.PI * brush.Radius * brush.Radius);
            }

            return brush.Width * brush.Height;
        }

        /// <summary>Narrow side: circle diameter, or the smaller rect side.</summary>
        public static float NarrowSide(BrushShape brush)
        {
            if (brush.Kind == BrushKind.Circle)
            {
                return brush.Radius * 2f;
            }

            return brush.Width < brush.Height ? brush.Width : brush.Height;
        }

        public static float LongSide(BrushShape brush)
        {
            if (brush.Kind == BrushKind.Circle)
            {
                return brush.Radius * 2f;
            }

            return brush.Width > brush.Height ? brush.Width : brush.Height;
        }

        /// <summary>
        /// L1 lattice-phase fix: a rect narrower than 4 m has its narrow axis centred
        /// on a sample line, so a 2 m band always covers one full-weight column.
        /// </summary>
        public static BrushShape SnapNarrowAxis(BrushShape brush)
        {
            if (brush == null || brush.Kind != BrushKind.Rect)
            {
                return brush;
            }

            if (Math.Abs(brush.YawDegrees) > 1e-3f)
            {
                // Rotated narrow axes do not align with the world sample lines.
                return brush;
            }

            bool snapX = brush.Width < 4f && brush.Width <= brush.Height;
            bool snapZ = brush.Height < 4f && brush.Height <= brush.Width;
            if (!snapX && !snapZ)
            {
                return brush;
            }

            float centreX = snapX ? SnapToSampleLine(brush.CentreX) : brush.CentreX;
            float centreZ = snapZ ? SnapToSampleLine(brush.CentreZ) : brush.CentreZ;
            return BrushShape.Rect(centreX, centreZ, brush.Width, brush.Height,
                                   brush.YawDegrees, brush.FalloffMeters);
        }

        public static float SnapToSampleLine(float metres)
        {
            return WorldSampleGrid.MetresFromSample(WorldSampleGrid.NearestSampleFromMetres(metres));
        }

        public static JobPlan BuildPlan(LandscapeOp op, in OpParams parameters, BrushShape brush,
                                        ITerrainSurfaceSource surfaces,
                                        out float[] targetDelta, out float nominalCut, out float nominalFill)
        {
            if (brush == null)
            {
                throw new ArgumentNullException(nameof(brush));
            }

            GetSampleRect(brush, out int x0, out int z0, out int width, out int height);
            int count = width * height;
            var current = new float[count];
            if (!LandscapeSurfaceIO.TryRead(surfaces, x0, z0, width, height, current))
            {
                throw new InvalidOperationException("A brush sample has no terrain surface.");
            }

            var weights = new float[count];
            brush.FillWeights(x0, z0, width, height, weights);
            targetDelta = new float[count];
            Ops.ComputeDelta(op, parameters, new HeightPatch(x0, z0, width, height, current), weights,
                             targetDelta);
            JobPlan plan = JobPlanner.Build(x0, z0, width, height, targetDelta);
            ResolveNominal(op, parameters, brush, targetDelta, out nominalCut, out nominalFill);
            return plan;
        }

        private static int CellAt(int worldSample)
        {
            return (int)Math.Floor(WorldSampleGrid.MetresFromSample(worldSample) /
                                   (double)LandscapeConstants.CellSizeMeters);
        }

        public static int CellAtWorldSample(int worldSample)
        {
            return CellAt(worldSample);
        }

        private static void ResolveNominal(LandscapeOp op, in OpParams parameters, BrushShape brush,
                                           float[] targetDelta, out float cut, out float fill)
        {
            if (op == LandscapeOp.Lower || op == LandscapeOp.Raise)
            {
                float volume = Area(brush) * Math.Abs(parameters.Amount);
                cut = op == LandscapeOp.Lower ? volume : 0f;
                fill = op == LandscapeOp.Raise ? volume : 0f;
                return;
            }

            VolumeResult measured = VolumeMeter.Measure(targetDelta);
            cut = measured.CutM3;
            fill = measured.FillM3;
        }
    }
}
