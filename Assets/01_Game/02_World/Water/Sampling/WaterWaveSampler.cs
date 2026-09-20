using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// CPU evaluation of the Gerstner sum, matching the shader's HLSL implementation term for term.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE reference implementation of the wave surface. The shader duplicates this maths in HLSL because a GPU cannot
    ///     call into C#, and the two are kept honest by <c>WaterWaveParityTests</c>, which evaluates the C# entry points
    ///     and a C# mirror of the HLSL expressions over a grid of positions and times and asserts they agree.
    ///     </para>
    ///     <para>
    ///     TWO phase conventions live here and they MUST agree. <see cref="Sample"/> uses each wave's own phase speed to
    ///     derive its angular frequency; the shader form derives the wavenumber from the angular frequency using
    ///     <see cref="ReferenceSpeedMetersPerSecond"/>. Because the wave set is built with
    ///     <c>angularFrequency = wavenumber * speed</c> and the reference speed is one, both recover the same wavenumber -
    ///     which is what lets the shader carry one float4 per wave instead of two. Changing either side without the other
    ///     breaks parity silently, so <see cref="ReferenceSpeedMetersPerSecond"/> mirrors
    ///     <c>ZOMBERA_WATER_REFERENCE_SPEED</c> in <c>ZomberaWaterWaves.hlsl</c> and the two must be edited together.
    ///     </para>
    ///     <para>
    ///     Allocation-free and free of Unity object access, so it is safe to call per query per frame and usable from a
    ///     plain EditMode test.
    ///     </para>
    /// </remarks>
    public static class WaterWaveSampler
    {
        /// <summary>
        ///     Phase speed the shader uses to recover a wavenumber from an angular frequency. Mirrors
        ///     <c>ZOMBERA_WATER_REFERENCE_SPEED</c> in the HLSL include; the two must be changed together.
        /// </summary>
        public const float ReferenceSpeedMetersPerSecond = 1f;

        /// <summary>Vertical displacement of the surface at a world XZ, in metres relative to the still-water level.</summary>
        public static float SampleHeight(in WaterWaveParameters parameters, Vector2 pointXZ) =>
            Sample(parameters, pointXZ, out _, out _);

        /// <summary>
        ///     Full Gerstner sample: the horizontal as well as vertical displacement, and the analytic normal.
        /// </summary>
        /// <remarks>
        ///     The horizontal displacement is why this reports a modified XZ: a Gerstner wave moves surface material toward
        ///     the crests, so the surface point above a given world XZ is not the point that started there. Callers that
        ///     only want a buoyancy height can ignore it; callers placing an object ON the surface need it.
        /// </remarks>
        /// <param name="displacedXZ">Surface XZ after horizontal Gerstner displacement.</param>
        /// <param name="normal">Upward surface normal, normalized.</param>
        /// <returns>Vertical displacement in metres relative to the still-water level.</returns>
        public static float Sample(
            in WaterWaveParameters parameters,
            Vector2 pointXZ,
            out Vector2 displacedXZ,
            out Vector3 normal)
        {
            var scale = parameters.AmplitudeScale;
            var displaced = pointXZ;
            var tangent = new Vector3(1f, 0f, 0f);
            var binormal = new Vector3(0f, 0f, 1f);
            var height = 0f;
            if (Mathf.Approximately(scale, 0f))
            {
                displacedXZ = pointXZ;
                normal = Vector3.up;
                return 0f;
            }

            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
            {
                var wave = parameters.GetWave(i);
                if (wave.IsZero)
                    continue;

                var amplitude = wave.Amplitude * scale;
                var k = wave.WaveNumber;
                var frequency = wave.AngularFrequency;
                var phase = k * Vector2.Dot(wave.Direction, pointXZ) - frequency * parameters.Time;
                var sinPhase = Mathf.Sin(phase);
                var cosPhase = Mathf.Cos(phase);

                // Gerstner vertical term plus the horizontal term that sharpens the crest.
                height += amplitude * sinPhase;
                displaced += wave.Direction * (wave.Steepness / k * amplitude * cosPhase);

                // Analytic derivatives, accumulated into the tangent frame. Mirrors ZomberaWaterWaveNormal in HLSL.
                var steepnessAmplitude = wave.Steepness * amplitude;
                tangent.x -= steepnessAmplitude * wave.Direction.x * wave.Direction.x * sinPhase;
                tangent.z -= steepnessAmplitude * wave.Direction.x * wave.Direction.y * sinPhase;
                binormal.x -= steepnessAmplitude * wave.Direction.x * wave.Direction.y * sinPhase;
                binormal.z -= steepnessAmplitude * wave.Direction.y * wave.Direction.y * sinPhase;

                var verticalSlope = k * amplitude * cosPhase;
                tangent.y += wave.Direction.x * verticalSlope;
                binormal.y += wave.Direction.y * verticalSlope;
            }

            displacedXZ = displaced;
            normal = Vector3.Cross(binormal, tangent).normalized;
            if (normal.y < 0f)
                normal = -normal;
            return height;
        }

        /// <summary>
        ///     Evaluates the sum in the form the SHADER uses, so the two can be compared directly.
        /// </summary>
        /// <remarks>
        ///     A separate entry point rather than a flag on <see cref="Sample"/> because the point of it is to be an
        ///     independent transcription: if both paths shared code there would be nothing for the parity test to compare.
        ///     This mirrors the height function in <c>ZomberaWaterWaves.hlsl</c>, including its phase convention.
        /// </remarks>
        public static float SampleHeightShaderForm(in WaterWaveParameters parameters, Vector2 pointXZ)
        {
            var scale = parameters.AmplitudeScale;
            if (Mathf.Approximately(scale, 0f))
                return 0f;

            var total = 0f;
            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
            {
                var wave = parameters.GetWave(i);
                if (wave.IsZero)
                    continue;

                // Mirrors ZomberaWaterWaveHeight exactly: one phase term, one sine, one amplitude.
                var phase = wave.WaveNumber * Vector2.Dot(wave.Direction, pointXZ) - wave.AngularFrequency * parameters.Time;
                total += wave.Amplitude * scale * Mathf.Sin(phase);
            }

            return total;
        }

        /// <summary>
        ///     Evaluates the normal in the form the SHADER uses.
        /// </summary>
        /// <remarks>
        ///     Mirrors <c>ZomberaWaterWaveNormal</c>: accumulate a tangent/binormal frame per wave from the wave's OWN
        ///     steepness and wavenumber, then cross it once. Every term comes from the wave rather than being reconstructed
        ///     from the amplitude, because reconstruction is a second arithmetic path that can drift.
        /// </remarks>
        public static Vector3 SampleNormalShaderForm(in WaterWaveParameters parameters, Vector2 pointXZ)
        {
            var scale = parameters.AmplitudeScale;
            if (Mathf.Approximately(scale, 0f))
                return Vector3.up;

            var tangent = new Vector3(1f, 0f, 0f);
            var binormal = new Vector3(0f, 0f, 1f);
            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
            {
                var wave = parameters.GetWave(i);
                if (wave.IsZero)
                    continue;

                var phase = wave.WaveNumber * Vector2.Dot(wave.Direction, pointXZ) - wave.AngularFrequency * parameters.Time;
                var sinPhase = Mathf.Sin(phase);
                var cosPhase = Mathf.Cos(phase);
                var amplitude = wave.Amplitude * scale;
                var steepnessAmplitude = wave.Steepness * amplitude;

                tangent.x -= steepnessAmplitude * wave.Direction.x * wave.Direction.x * sinPhase;
                tangent.z -= steepnessAmplitude * wave.Direction.x * wave.Direction.y * sinPhase;
                binormal.x -= steepnessAmplitude * wave.Direction.x * wave.Direction.y * sinPhase;
                binormal.z -= steepnessAmplitude * wave.Direction.y * wave.Direction.y * sinPhase;

                var verticalSlope = wave.WaveNumber * amplitude * cosPhase;
                tangent.y += wave.Direction.x * verticalSlope;
                binormal.y += wave.Direction.y * verticalSlope;
            }

            var normal = Vector3.Cross(binormal, tangent).normalized;
            return normal.y < 0f ? -normal : normal;
        }
    }
}
