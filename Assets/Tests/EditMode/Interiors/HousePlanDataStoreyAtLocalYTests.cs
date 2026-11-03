// Scope: StoreyAtLocalY floor-line buckets, ULP tolerance and plan clamps.
using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Tests.Interiors
{
    /// <summary>Pins the 1e-4-storey line tolerance that keeps editor floor lines on the upper storey.</summary>
    public sealed class HousePlanDataStoreyAtLocalYTests
    {
        private const int StoreyCount = 15;
        private const float OriginY = 0.1f;
        private const float Height = 3f;

        private static HousePlanData Plan()
        {
            var plan = HousePlanData.Create(1, 1, StoreyCount);
            plan.originLocal = new Vector3(0f, OriginY, 0f);
            return plan;
        }

        private static float WithUlps(float value, int ulps)
        {
            var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
            return BitConverter.ToSingle(BitConverter.GetBytes(bits + ulps), 0);
        }

        [Test]
        public void GeneratedFloorLinesAreOnTheirOwnStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = plan.StoreyBaseLocalY(n);
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(n), "generated line " + n);
            }
        }

        [Test]
        public void LiteralFloorLinesAreOnTheirOwnStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = (float)(0.1 + 3.0 * n);
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(n), "literal line " + n + " y=" + y.ToString("R"));
            }
        }

        [Test]
        public void ValuesWithinFourUlpsOfFloorLineAreUpperStorey()
        {
            var plan = Plan();
            foreach (var ulps in new[] { -4, -2, -1, 1, 2, 4 })
            {
                for (var n = 0; n < StoreyCount; n++)
                {
                    var y = WithUlps(plan.StoreyBaseLocalY(n), ulps);
                    Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(n), "n=" + n + " ulps=" + ulps);
                }
            }
        }

        [Test]
        public void OneMillimetreBelowFloorLineStaysOnLowerStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = plan.StoreyBaseLocalY(n) - 0.001f;
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(Math.Max(0, n - 1)), "n=" + n);
            }
        }

        [Test]
        public void OneCentimetreBelowFloorLineStaysOnLowerStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = plan.StoreyBaseLocalY(n) - 0.01f;
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(Math.Max(0, n - 1)), "n=" + n);
            }
        }

        [Test]
        public void OneMillimetreAboveFloorLineIsUpperStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = plan.StoreyBaseLocalY(n) + 0.001f;
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(n), "n=" + n);
            }
        }

        [Test]
        public void TwoPointFiveMetresAboveFloorLineStaysOnSameStorey()
        {
            var plan = Plan();
            for (var n = 0; n < StoreyCount; n++)
            {
                var y = plan.StoreyBaseLocalY(n) + 2.5f;
                Assert.That(plan.StoreyAtLocalY(y), Is.EqualTo(n), "n=" + n);
            }
        }

        [Test]
        public void BelowOriginClampsToStoreyZero()
        {
            var plan = Plan();
            Assert.That(plan.StoreyAtLocalY(plan.originLocal.y - 1f), Is.EqualTo(0));
        }

        [Test]
        public void AboveTopClampsToLastStorey()
        {
            var plan = Plan();
            Assert.That(plan.StoreyAtLocalY(plan.StoreyBaseLocalY(StoreyCount) + 1f), Is.EqualTo(StoreyCount - 1));
        }
    }
}
