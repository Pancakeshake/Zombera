#ifndef ZOMBERA_WATER_WAVES_INCLUDED
#define ZOMBERA_WATER_WAVES_INCLUDED

// Wave evaluation, shared by the water shader and by anything else that needs to agree with it.
//
// THIS IS THE PARITY CONTRACT, AND NOTHING ENFORCES IT. WaterWaveSampler.Sample in C# and the two functions below are
// meant to compute the same surface. What exists is WaterWaveSamplingTests, which compares the C# sampler against a C#
// transcription of these functions - it never compiles or runs this file. So editing ONE side silently makes a queried
// surface disagree with the drawn one: floating objects sink or hover, and nothing else in the project reports it.
// Re-check both sides by hand whenever this file changes.
//
// Wave packing, one float4 per slot (see WaterMaterialSet.ToVector):
//   x = wavenumber k (radians per metre)
//   y = angular frequency omega (radians per second)
//   z = amplitude in metres, ALREADY scaled by the wave set's amplitude scale
//   w = steepness Q
//
// The DIRECTION travels in a parallel array (_WaveDirections), because a float4 is full. Sending the wavenumber and the
// steepness rather than deriving them from the angular frequency is deliberate: any derivation is a second arithmetic
// path that can drift from the CPU's, and a drift here is invisible in every test except a parity one.

#define ZOMBERA_WATER_MAX_WAVES 4

// Vertical surface displacement in metres relative to the still-water level.
float ZomberaWaterWaveHeight(float2 worldXZ, float2 direction, float4 wave, float time, float amplitudeScale)
{
    float phase = (wave.x * dot(direction, worldXZ)) - (wave.y * time);
    return wave.z * amplitudeScale * sin(phase);
}

// Adds this wave's contribution to a running Gerstner tangent/binormal frame.
//
// The frame is accumulated across waves and crossed once by the caller, exactly as WaterWaveSampler.Sample does it.
// Writing it as an accumulate step rather than as a self-contained normal keeps the two implementations structurally
// identical, which is what makes the parity test meaningful rather than approximate.
void ZomberaWaterAccumulateFrame(float2 worldXZ, float2 direction, float4 wave, float time, float amplitudeScale, inout float3 tangent, inout float3 binormal)
{
    float phase = (wave.x * dot(direction, worldXZ)) - (wave.y * time);
    float sinPhase = sin(phase);
    float cosPhase = cos(phase);
    float amplitude = wave.z * amplitudeScale;
    float steepnessAmplitude = wave.w * amplitude;

    tangent.x -= steepnessAmplitude * direction.x * direction.x * sinPhase;
    tangent.z -= steepnessAmplitude * direction.x * direction.y * sinPhase;
    binormal.x -= steepnessAmplitude * direction.x * direction.y * sinPhase;
    binormal.z -= steepnessAmplitude * direction.y * direction.y * sinPhase;

    float verticalSlope = wave.x * amplitude * cosPhase;
    tangent.y += direction.x * verticalSlope;
    binormal.y += direction.y * verticalSlope;
}

// Crosses an accumulated frame into an upward normal.
float3 ZomberaWaterFrameToNormal(float3 tangent, float3 binormal)
{
    float3 normal = normalize(cross(binormal, tangent));
    return normal.y < 0.0 ? -normal : normal;
}

// Convenience: height for a whole wave set, matching WaterWaveSampler.SampleHeightShaderForm.
float ZomberaWaterWaveHeightAll(
    float2 worldXZ,
    float time,
    float4 directions[ZOMBERA_WATER_MAX_WAVES],
    float4 waves[ZOMBERA_WATER_MAX_WAVES],
    int waveCount,
    float amplitudeScale)
{
    float total = 0.0;
    for (int i = 0; i < ZOMBERA_WATER_MAX_WAVES; i++)
    {
        if (i >= waveCount)
            break;
        if (waves[i].z <= 0.0)
            continue;
        total += ZomberaWaterWaveHeight(worldXZ, directions[i].xy, waves[i], time, amplitudeScale);
    }

    return total;
}

// Convenience: full normal for a wave set, matching WaterWaveSampler.SampleNormalShaderForm.
float3 ZomberaWaterWaveNormal(
    float2 worldXZ,
    float time,
    float4 directions[ZOMBERA_WATER_MAX_WAVES],
    float4 waves[ZOMBERA_WATER_MAX_WAVES],
    int waveCount,
    float amplitudeScale)
{
    float3 tangent = float3(1.0, 0.0, 0.0);
    float3 binormal = float3(0.0, 0.0, 1.0);
    for (int i = 0; i < ZOMBERA_WATER_MAX_WAVES; i++)
    {
        if (i >= waveCount)
            break;
        if (waves[i].z <= 0.0)
            continue;
        ZomberaWaterAccumulateFrame(worldXZ, directions[i].xy, waves[i], time, amplitudeScale, tangent, binormal);
    }

    return ZomberaWaterFrameToNormal(tangent, binormal);
}

#endif // ZOMBERA_WATER_WAVES_INCLUDED
