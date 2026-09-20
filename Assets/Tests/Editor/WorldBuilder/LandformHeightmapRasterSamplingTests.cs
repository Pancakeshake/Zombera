using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pins the bake's tabulated bilinear sampler to the shared one it replaces.
    /// </summary>
    /// <remarks>
    ///     The heightmap baker fills every sample of the whole world through <see cref="LandformFieldRasterSampler" />
    ///     rather than <see cref="LandformFieldSampling.SampleBilinear" />, purely so the tap resolution and its
    ///     clamps are paid once per column and row instead of once per sample. That is only safe while the two return
    ///     the SAME number: the baked terrain is what the carve validators, the coast assertion and every later stage
    ///     measure, so a disagreement is a different world and not a rounding difference. These tests exist so that
    ///     stays true by construction rather than by review.
    /// </remarks>
    public sealed class LandformHeightmapRasterSamplingTests
    {
        [Test]
        public void TabulatedSampler_MatchesBilinearSampling_AcrossARasterThatOverhangsTheField()
        {
            var field = new LandformField(37, 29, 15f, new Vector2(-240f, 90f));
            var rng = new System.Random(12345);
            for (var i = 0; i < field.WorldHeights.Length; i++)
                field.WorldHeights[i] = (float)(rng.NextDouble() * 700.0 - 60.0);

            // Deliberately starts outside the field on both axes and runs off the far edge, so the clamped border
            // taps - the case the tables resolve once instead of per sample - are exercised at both ends.
            const int res = 65;
            var worldX = new float[res];
            var worldZ = new float[res];
            for (var i = 0; i < res; i++)
            {
                worldX[i] = -400f + i * 22f;
                worldZ[i] = -150f + i * 22f;
            }

            var sampler = new LandformFieldRasterSampler();
            Assert.That(sampler.Prepare(field, worldX, worldZ, res), Is.True);

            for (var z = 0; z < res; z++)
            {
                for (var x = 0; x < res; x++)
                {
                    var expected = LandformFieldSampling.SampleBilinear(field, worldX[x], worldZ[z]);
                    var actual = sampler.Sample(field.WorldHeights, x, z);

                    // A MILLIMETRE, NOT EQUALITY, AND THE REASON IS THE COMPILER. Mathf.Lerp is a + (b - a) * t,
                    // which a code generator may contract into one fused multiply-add at one call site and leave
                    // as two rounded operations at the other - measured here at 2 ULP, which is 0.1 mm of terrain
                    // at 536 m. Demanding equality made this test fail on the last bit of the mantissa while the
                    // two agreed on every tap and weight. A wrong tap, a wrong weight, or a transposed row and
                    // column moves a sample by METRES, so this bound still fails on every error that matters.
                    Assert.That(
                        actual,
                        Is.EqualTo(expected).Within(1e-3f),
                        $"tabulated sample disagreed at column {x} row {z} ({worldX[x]}, {worldZ[z]})");
                }
            }
        }

        [Test]
        public void TabulatedSampler_InterpolatesHalfwayBetweenTwoCellCentres()
        {
            var field = new LandformField(4, 4, 10f, Vector2.zero);
            field.SetHeight(0, 0, 100f);
            field.SetHeight(1, 0, 200f);

            // Cell centres sit at 5 and 15 metres, so 10 is exactly midway: the expected value is the mean of the
            // two samples and nothing else, which fails loudly if a table is built with the wrong origin or stride.
            var worldX = new[] { 10f };
            var worldZ = new[] { 5f };
            var sampler = new LandformFieldRasterSampler();
            Assert.That(sampler.Prepare(field, worldX, worldZ, 1), Is.True);

            Assert.That(sampler.Sample(field.WorldHeights, 0, 0), Is.EqualTo(150f).Within(1e-3f));
        }

        [Test]
        public void TabulatedSampler_RefusesARasterLongerThanTheCoordinateArrays()
        {
            var field = new LandformField(8, 8, 15f, Vector2.zero);
            var sampler = new LandformFieldRasterSampler();

            Assert.That(
                sampler.Prepare(field, new float[4], new float[4], 8),
                Is.False,
                "a short coordinate array must be refused rather than read past its end");
            Assert.That(sampler.IsPrepared, Is.False);
        }
    }
}
