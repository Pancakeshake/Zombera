#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Wave-model tests: the CPU sampler, the shader-form parity, and the steepness normalisation that keeps a Gerstner
    /// surface from folding through itself.
    /// </summary>
    /// <remarks>
    ///     WHAT THESE DO AND DO NOT COVER. The shader cannot call into C#, so the same maths exists twice, and
    ///     <c>WaterWaveSampler.Sample</c> versus <c>SampleHeightShaderForm</c> is that duplication made testable. These
    ///     tests therefore pin the C# side against a C# transcription of the HLSL.
    ///     <para>
    ///     THEY DO NOT TEST THE SHADER. <c>ZomberaWaterWaves.hlsl</c> is never compiled or executed here, so a change to
    ///     the HLSL alone passes every test in this file while making a queried surface height stop matching the drawn
    ///     one - floating objects sink or hover, and nothing else in the project reports it. A real GPU-side test is
    ///     outstanding; until it exists, treat this file as half the contract.
    ///     </para>
    /// </remarks>
    public sealed class WaterWaveSamplingTests
    {
        private const float Tolerance = 1e-4f;

        private static WaterWaveParameters BuildParameters(float amplitudeScale = 1f, float time = 0f)
        {
            var waves = WaterWaveSettings.FromWind(windSpeedKph: 30f, strengthWeight: 1f, windDirectionDegrees: 35f);
            var parameters = waves.Parameters;
            parameters.AmplitudeScale = amplitudeScale;
            parameters.Time = time;
            return parameters;
        }

        [Test]
        public void WaveHeight_MatchesTheShaderFormAcrossAGrid()
        {
            var parameters = BuildParameters(time: 3.25f);
            for (var x = -120f; x <= 120f; x += 37f)
            {
                for (var z = -120f; z <= 120f; z += 41f)
                {
                    var point = new Vector2(x, z);
                    var sampled = WaterWaveSampler.SampleHeight(parameters, point);
                    var shaderForm = WaterWaveSampler.SampleHeightShaderForm(parameters, point);
                    Assert.AreEqual(
                        shaderForm, sampled, Tolerance,
                        $"Wave height disagrees with the shader form at {point}.");
                }
            }
        }

        [Test]
        public void WaveNormal_MatchesTheShaderFormAcrossAGrid()
        {
            var parameters = BuildParameters(time: 1.75f);
            for (var x = -90f; x <= 90f; x += 31f)
            {
                for (var z = -90f; z <= 90f; z += 29f)
                {
                    var point = new Vector2(x, z);
                    WaterWaveSampler.Sample(parameters, point, out _, out var sampled);
                    var shaderForm = WaterWaveSampler.SampleNormalShaderForm(parameters, point);
                    Assert.AreEqual(
                        shaderForm.x, sampled.x, 1e-3f, $"Normal X disagrees at {point}.");
                    Assert.AreEqual(
                        shaderForm.z, sampled.z, 1e-3f, $"Normal Z disagrees at {point}.");
                    Assert.AreEqual(
                        shaderForm.y, sampled.y, 1e-3f, $"Normal Y disagrees at {point}.");
                }
            }
        }

        [Test]
        public void Steepness_IsNormalizedSoTheSurfaceCannotFold()
        {
            var parameters = BuildParameters();
            var total = 0f;
            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
                total += parameters.GetWave(i).Steepness;

            Assert.LessOrEqual(total, 1f + 1e-4f, "Summed Gerstner steepness above 1 folds the surface.");
        }

        [Test]
        public void Calm_ProducesAFlatSurfaceAndAnUpNormal()
        {
            var calm = WaterWaveParameters.Calm;
            var point = new Vector2(123f, -456f);

            Assert.AreEqual(0f, WaterWaveSampler.SampleHeight(calm, point), Tolerance);
            WaterWaveSampler.Sample(calm, point, out var displaced, out var normal);
            Assert.AreEqual(point.x, displaced.x, Tolerance, "A flat surface does not displace its sample point.");
            Assert.AreEqual(point.y, displaced.y, Tolerance);
            Assert.AreEqual(Vector3.up.x, normal.x, Tolerance);
            Assert.AreEqual(Vector3.up.y, normal.y, Tolerance);
        }

        [Test]
        public void WaveHeight_IsBoundedByTheSummedAmplitudes()
        {
            var parameters = BuildParameters();
            var bound = 0f;
            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
                bound += parameters.GetWave(i).Amplitude * parameters.AmplitudeScale;

            for (var x = -200f; x <= 200f; x += 17f)
            {
                var height = WaterWaveSampler.SampleHeight(parameters, new Vector2(x, 0f));
                Assert.LessOrEqual(Mathf.Abs(height), bound + 1e-3f);
            }
        }

        /// <summary>The surface must actually move with time, or weather would have no visible effect.</summary>
        [Test]
        public void WaveHeight_ChangesWithTime()
        {
            var atRest = BuildParameters(time: 0f);
            var later = BuildParameters(time: 2.5f);
            var point = new Vector2(15f, 25f);

            var atRestHeight = WaterWaveSampler.SampleHeight(atRest, point);
            var laterHeight = WaterWaveSampler.SampleHeight(later, point);

            Assert.Greater(
                Mathf.Abs(laterHeight - atRestHeight), 1e-5f,
                "The surface must actually move with time, or weather would have no visible effect.");
        }

        [Test]
        public void WindSpeed_ScalesWaveHeight()
        {
            var calm = WaterWaveSettings.FromWind(6f, 0.2f, 0f);
            var storm = WaterWaveSettings.FromWind(55f, 1f, 0f);

            Assert.Greater(storm.SignificantHeightMeters, calm.SignificantHeightMeters);
            Assert.Greater(
                storm.Parameters.MaxTroughDepth(), calm.Parameters.MaxTroughDepth(),
                "A storm must have a deeper trough than a calm.");
        }

        [Test]
        public void NoWind_ProducesNoWaves()
        {
            var dead = WaterWaveSettings.FromWind(0f, 1f, 0f);
            Assert.AreEqual(0f, dead.SignificantHeightMeters, 1e-6f);
            Assert.AreEqual(0, dead.Parameters.ActiveWaveCount);        }
    }
}
#endif
