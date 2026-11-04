// Circle/rect falloff shape and the yaw-90 equals swapped-rect identity.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class BrushTests
    {
        [Test]
        public void Circle_IsOneAtCentreAndZeroBeyondRadius()
        {
            var brush = BrushShape.Circle(10f, 20f, 8f, 3f);
            Assert.AreEqual(1f, brush.Weight(10f, 20f), 1e-6f);
            Assert.AreEqual(0f, brush.Weight(18.001f, 20f), 0f);
            Assert.AreEqual(0f, brush.Weight(10f, 28.5f), 0f);
        }

        [Test]
        public void Circle_FalloffIsMonotoneAndHalfAtMidBand()
        {
            const float radius = 10f;
            const float falloff = 4f;
            var brush = BrushShape.Circle(0f, 0f, radius, falloff);
            float previous = 2f;
            for (int i = 0; i <= 40; i++)
            {
                float distance = radius - falloff + falloff * i / 40f;
                float weight = brush.Weight(distance, 0f);
                Assert.LessOrEqual(weight, previous + 1e-6f);
                previous = weight;
            }

            float mid = brush.Weight(radius - falloff * 0.5f, 0f);
            Assert.AreEqual(0.5f, mid, 1e-5f);
            Assert.AreEqual(1f, brush.Weight(radius - falloff - 0.5f, 0f), 1e-6f);
        }

        [Test]
        public void Rect_Yaw90_EqualsSwappedRectAtYaw0()
        {
            var rotated = BrushShape.Rect(3f, -2f, 10f, 4f, 90f, 2f);
            var swapped = BrushShape.Rect(3f, -2f, 4f, 10f, 0f, 2f);
            for (int z = -8; z <= 8; z++)
            {
                for (int x = -8; x <= 8; x++)
                {
                    float px = 3f + x * 1.1f;
                    float pz = -2f + z * 1.1f;
                    Assert.AreEqual(swapped.Weight(px, pz), rotated.Weight(px, pz), 1e-5f,
                                    "at " + px + "," + pz);
                }
            }
        }

        [Test]
        public void FillWeights_WritesTheWholeRect()
        {
            var brush = BrushShape.Circle(0f, 0f, 20f, 4f);
            var weights = new float[5 * 4];
            brush.FillWeights(0, 0, 5, 4, weights);
            Assert.AreEqual(1f, weights[0], 1e-6f);
            Assert.Greater(weights[2 + 1 * 5], 0f);
        }

        [Test]
        public void CircleBounds_AreTheOuterRadius()
        {
            var brush = BrushShape.Circle(100f, 200f, 12f, 5f);
            Assert.AreEqual(88f, brush.MinX, 1e-5f);
            Assert.AreEqual(112f, brush.MaxX, 1e-5f);
            Assert.AreEqual(188f, brush.MinZ, 1e-5f);
            Assert.AreEqual(212f, brush.MaxZ, 1e-5f);
        }
    }
}
