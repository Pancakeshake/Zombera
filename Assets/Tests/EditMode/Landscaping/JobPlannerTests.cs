// Cells, 0.5 m layers, pass order, <=0.5 m slices, slice sums, maxWorkers.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class JobPlannerTests
    {
        [Test]
        public void TenByTenTwoMetrePit_IsFourCellsFourLayersSixteenUnits()
        {
            JobPlan plan = BuildFlatPlan(6, 6, -2f);
            Assert.AreEqual(4, plan.CellCount);
            Assert.AreEqual(4, plan.MaxLayers);
            Assert.AreEqual(16, plan.UnitCount);
            Assert.AreEqual(4, plan.MaxWorkers);
        }

        [Test]
        public void PassOrder_EmitsEveryLayerZeroUnitBeforeLayerOne()
        {
            JobPlan plan = BuildFlatPlan(6, 6, -2f);
            int previousLayer = -1;
            var perLayer = new int[plan.MaxLayers];
            for (int u = 0; u < plan.UnitCount; u++)
            {
                WorkUnit unit = plan.GetUnit(u);
                Assert.GreaterOrEqual(unit.Layer, previousLayer);
                previousLayer = unit.Layer;
                perLayer[unit.Layer]++;
            }

            for (int layer = 0; layer < plan.MaxLayers; layer++)
            {
                Assert.AreEqual(4, perLayer[layer], "layer " + layer);
            }
        }

        [Test]
        public void NoUnitSlice_ExceedsHalfAMetre()
        {
            JobPlan plan = BuildFlatPlan(6, 6, -2f);
            var scratch = new float[36];
            for (int u = 0; u < plan.UnitCount; u++)
            {
                plan.FillUnitDelta(u, scratch);
                for (int i = 0; i < scratch.Length; i++)
                {
                    Assert.LessOrEqual(Math.Abs(scratch[i]), 0.5f + 1e-5f);
                }
            }
        }

        [Test]
        public void SumOfSlices_EqualsTheTargetDelta()
        {
            JobPlan plan = BuildFlatPlan(6, 6, -2f);
            var scratch = new float[36];
            var total = new float[36];
            for (int u = 0; u < plan.UnitCount; u++)
            {
                plan.FillUnitDelta(u, scratch);
                for (int i = 0; i < total.Length; i++)
                {
                    total[i] += scratch[i];
                }
            }

            for (int i = 0; i < total.Length; i++)
            {
                Assert.AreEqual(-2f, total[i], 0.001f, "sample " + i);
            }
        }

        [Test]
        public void NearestUnfinishedInPass_StaysOnTheCurrentPass()
        {
            JobPlan plan = BuildFlatPlan(6, 6, -2f);
            Assert.AreEqual(0, plan.CurrentPass);
            int first = plan.NearestUnfinishedInPass(0f, 0f);
            Assert.GreaterOrEqual(first, 0);
            Assert.AreEqual(0, plan.GetUnit(first).Layer);

            for (int u = 0; u < plan.UnitCount; u++)
            {
                if (plan.GetUnit(u).Layer == 0)
                {
                    plan.MarkDone(u);
                }
            }

            Assert.AreEqual(1, plan.CurrentPass);
            int second = plan.NearestUnfinishedInPass(0f, 0f);
            Assert.GreaterOrEqual(second, 0);
            Assert.AreEqual(1, plan.GetUnit(second).Layer);
        }

        [Test]
        public void MaxWorkers_IsCappedAtEight()
        {
            JobPlan plan = BuildFlatPlan(41, 41, 1f);
            Assert.Greater(plan.CellCount, 8);
            Assert.AreEqual(8, plan.MaxWorkers);
        }

        private static JobPlan BuildFlatPlan(int width, int height, float target)
        {
            var delta = new float[width * height];
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = target;
            }

            return JobPlanner.Build(0, 0, width, height, delta);
        }
    }
}
