// InteriorFillTests.cs
// EditMode coverage for the cut-away house interior fill: easing, ambient scale and the
// GameEnvironment focus signal. The ambient scale must never touch the stealth light value.

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core.Environment;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class InteriorFillTests
    {
        private const float Tolerance = 1e-6f;

        [SetUp]
        public void SetUp()
        {
            GameEnvironment.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            GameEnvironment.ResetForTests();
        }

        [Test]
        public void Ease_ReachesOneInHalfASecond()
        {
            var fill = 0f;
            for (var i = 0; i < 50; i++)
                fill = InteriorFillMath.Ease(fill, true, 0.01f, 0.5f);

            Assert.AreEqual(1f, fill, 0f);
        }

        [Test]
        public void Ease_ReachesZeroInHalfASecond()
        {
            var fill = 1f;
            for (var i = 0; i < 50; i++)
                fill = InteriorFillMath.Ease(fill, false, 0.01f, 0.5f);

            Assert.AreEqual(0f, fill, 0f);
        }

        [Test]
        public void Ease_NeverOvershoots()
        {
            var fill = 0f;
            for (var i = 0; i < 200; i++)
            {
                fill = InteriorFillMath.Ease(fill, true, 0.016f, 0.5f);
                Assert.IsTrue(fill >= 0f && fill <= 1f, $"inside fill {fill}");
            }

            Assert.AreEqual(1f, fill, 0f);

            for (var i = 0; i < 200; i++)
            {
                fill = InteriorFillMath.Ease(fill, false, 0.016f, 0.5f);
                Assert.IsTrue(fill >= 0f && fill <= 1f, $"outside fill {fill}");
            }

            Assert.AreEqual(0f, fill, 0f);
        }

        [Test]
        public void Ease_ClampsLargeStepsAndSnapsWhenEaseIsNonPositive()
        {
            Assert.AreEqual(1f, InteriorFillMath.Ease(0.9f, true, 10f, 0.5f), 0f);
            Assert.AreEqual(0f, InteriorFillMath.Ease(0.1f, false, 10f, 0.5f), 0f);
            Assert.AreEqual(1f, InteriorFillMath.Ease(0.3f, true, 0.016f, 0f), 0f);
            Assert.AreEqual(0f, InteriorFillMath.Ease(0.7f, false, 0.016f, -1f), 0f);
        }

        [Test]
        public void Ease_AtRest_IsAFixedPoint_SoTheTickCanDoNothing()
        {
            // CONTROL: outside with fill already 0, the per-frame ease returns the same value and
            // the applied ambient scale is exactly 1 for every frame delta.
            float[] deltas = { 0f, 0.001f, 0.016f, 0.25f, 5f };
            foreach (var delta in deltas)
            {
                Assert.AreEqual(0f, InteriorFillMath.Ease(0f, false, delta, 0.5f), 0f);
                Assert.AreEqual(1f, InteriorFillMath.AmbientScale(0f, 0.6f), 0f);
            }
        }

        [Test]
        public void AmbientScale_ZeroFillIsExactlyOne()
        {
            // CONTROL: with fill 0 the lever must reproduce the unmodified input bit-for-bit.
            var input = 0.437f;
            var scale = InteriorFillMath.AmbientScale(0f, 0.6f);
            var applied = input * scale;

            Assert.AreEqual(1f, scale, 0f);
            Assert.IsTrue(applied == input, $"{applied:R} vs {input:R}");
        }

        [Test]
        public void AmbientScale_FullFillAtPointSix()
        {
            Assert.AreEqual(1.6f, InteriorFillMath.AmbientScale(1f, 0.6f), Tolerance);
            Assert.AreEqual(1f, InteriorFillMath.AmbientScale(-1f, 0.6f), Tolerance);
            Assert.AreEqual(1.6f, InteriorFillMath.AmbientScale(2f, 0.6f), Tolerance);
        }

        [Test]
        public void RepeatedApplication_OnTheSameInputDoesNotCompound()
        {
            var scale = InteriorFillMath.AmbientScale(0.5f, 0.6f);
            var baseKey = 0.4f;
            var applied = baseKey;

            for (var i = 0; i < 32; i++)
            {
                // The lever rebuilds from the cached base value, never from its last output.
                applied = baseKey * InteriorFillMath.AmbientScale(0.5f, 0.6f);
                Assert.AreEqual(scale, InteriorFillMath.AmbientScale(0.5f, 0.6f), 0f);
            }

            Assert.AreEqual(baseKey * scale, applied, Tolerance);
        }

        [Test]
        public void PublishInteriorFocus_DoesNotChangeAmbientLight01()
        {
            GameEnvironment.PublishClock(21f, 2, 0f);
            GameEnvironment.PublishWeather("Clear", 0f, 0f);
            var before = GameEnvironment.AmbientLight01;

            GameEnvironment.PublishInteriorFocus(true, 5);

            Assert.IsTrue(GameEnvironment.AmbientLight01 == before, "inside must not move gameplay light");
            Assert.IsTrue(GameEnvironment.InteriorFocusInside);
            Assert.AreEqual(5, GameEnvironment.InteriorFocusHouseId);

            GameEnvironment.PublishInteriorFocus(false, 5);

            Assert.IsTrue(GameEnvironment.AmbientLight01 == before, "outside must not move gameplay light");
            Assert.IsFalse(GameEnvironment.InteriorFocusInside);
            Assert.AreEqual(-1, GameEnvironment.InteriorFocusHouseId);
        }

        [Test]
        public void InteriorFocusChanged_RaisesOncePerRealChange()
        {
            var insides = new List<bool>();
            var houses = new List<int>();
            GameEnvironment.InteriorFocusChanged += (inside, houseId) =>
            {
                insides.Add(inside);
                houses.Add(houseId);
            };

            GameEnvironment.PublishInteriorFocus(true, 5);
            GameEnvironment.PublishInteriorFocus(true, 5);
            GameEnvironment.PublishInteriorFocus(true, 7);
            GameEnvironment.PublishInteriorFocus(true, 7);
            GameEnvironment.PublishInteriorFocus(false, 7);
            GameEnvironment.PublishInteriorFocus(false, 9);
            GameEnvironment.PublishInteriorFocus(false, -1);
            GameEnvironment.PublishInteriorFocus(true, 5);

            CollectionAssert.AreEqual(new[] { true, true, false, true }, insides);
            CollectionAssert.AreEqual(new[] { 5, 7, -1, 5 }, houses);
        }

        [Test]
        public void ResetForTests_ClearsInteriorFocusAndSubscribers()
        {
            var raised = 0;
            GameEnvironment.InteriorFocusChanged += (inside, houseId) => raised++;

            GameEnvironment.PublishInteriorFocus(true, 5);
            Assert.AreEqual(1, raised);

            GameEnvironment.ResetForTests();

            Assert.IsFalse(GameEnvironment.InteriorFocusInside);
            Assert.AreEqual(-1, GameEnvironment.InteriorFocusHouseId);

            GameEnvironment.PublishInteriorFocus(true, 5);
            Assert.AreEqual(1, raised);
        }
    }
}
