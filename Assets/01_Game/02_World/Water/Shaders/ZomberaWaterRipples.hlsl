#ifndef ZOMBERA_WATER_RIPPLES_INCLUDED
#define ZOMBERA_WATER_RIPPLES_INCLUDED

// Ripple inputs live outside UnityPerMaterial on purpose. They are set only by the VFX director, so an unset global
// is 0 and every water material in a menu, an editor scene or a session without rain stays exactly as it was.
float _ZomberaRain01;
float _ZomberaRainRippleStrength;
float _ZomberaInteractionRippleStrength;
float4 _ZomberaRippleClock; // x now, y lifetime, z speed, w live source count
float4 _ZomberaRipples[16]; // x, z, startTime, strength

#define ZOMBERA_RIPPLE_SOURCE_COUNT 16
// Rings are heights in metres, never slopes: the gradient below is the exact radial derivative of that height.
// Rain: the narrow band's wavenumber is 2*pi/(0.55 * 0.14) = 81.6 rad/m, so 0.0035 m gives a peak slope of
// about 0.29 plus the envelope term, about 0.33. Interaction: 2*pi/0.35 = 17.95 rad/m, so 0.012 m gives about
// 0.22 plus its envelope, about 0.24. Both land in the 0.2-0.35 range a water ring should tilt the normal by.
#define ZOMBERA_RAIN_RIPPLE_HEIGHT 0.0035
#define ZOMBERA_INTERACTION_RIPPLE_HEIGHT 0.012
#define ZOMBERA_INTERACTION_WAVELENGTH 0.35

// World coordinates reach kilometres, so a sine hash on the raw cell id lost precision (and differed by GPU
// vendor) at 1e5-1e6; pcg2d wraps exactly for every integer cell. One call gives two of the four values we need.
uint2 ZomberaPcg2d(uint2 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v ^= v >> 16u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v ^= v >> 16u;
    return v;
}

float4 ZomberaRippleHashes(int2 cellId)
{
    uint2 first = ZomberaPcg2d(asuint(cellId));
    uint2 second = ZomberaPcg2d(asuint(cellId + int2(7919, 104729)));
    // (v >> 8) * 2^-24 maps the top 24 bits to [0, 1).
    return float4((first >> 8) * (1.0 / 16777216.0), (second >> 8) * (1.0 / 16777216.0));
}

// One rain layer. The jitter is limited to +-0.15 cell and the largest ring to 0.35 cell, so the centre and the ring
// stay inside their own cell; that is what lets the whole effect use a single cell lookup with no neighbour samples.
void ZomberaRainLayer(
    float2 worldXZ,
    float cell,
    float2 cellOffset,
    float time,
    float rainAmount,
    float viewFade,
    inout float2 gradient)
{
    float2 grid = worldXZ / cell + cellOffset;
    int2 cellId = (int2)floor(grid);
    float2 local = frac(grid);
    float4 hashes = ZomberaRippleHashes(cellId);
    float2 jitter = hashes.xy * 0.3 - 0.15;
    float2 delta = (local - (0.5 + jitter)) * cell;
    float distanceFromCentre = length(delta);

    // A second hash gates the drop. Multiplying the amplitude by rainAmount would keep every drop equally strong in a
    // drizzle; gating instead makes light rain sparse while a downpour covers the surface.
    float active = step(hashes.z, rainAmount);
    float phase = frac(time * 1.1 + hashes.w);
    float radius = phase * 0.35 * cell;
    float radial = distanceFromCentre - radius;

    // Height = H * amplitude * saturate(1 - |q|/width) * sin(q*k), differentiated exactly. The envelope is zero at
    // +-one wavelength, so the ring ends without a step and the derivative still comes from the same two hashes.
    float width = cell * 0.14;
    float invWidth = 1.0 / width;
    float waveNumber = 6.2831853 * invWidth;
    float envelope = saturate(1.0 - abs(radial) * invWidth);
    // Outside the band the height is constant zero, so the envelope's derivative is zero there, not -sign/width.
    float inside = 1.0 - step(width, abs(radial));
    float sine = sin(radial * waveNumber);
    float cosine = cos(radial * waveNumber);
    float slope = (cosine * waveNumber * envelope - sine * sign(radial) * invWidth * inside)
                  * ZOMBERA_RAIN_RIPPLE_HEIGHT;
    float amplitude = (1.0 - phase) * (1.0 - phase);

    float2 direction = distanceFromCentre > 0.0001 ? delta / distanceFromCentre : float2(0.0, 0.0);
    gradient += direction * (slope * amplitude * active * viewFade);
}

float3 ZomberaApplyRipples(float3 normalWS, float2 worldXZ, float viewDistance, float time)
{
    float rainAmount = saturate(_ZomberaRain01) * _ZomberaRainRippleStrength;
    float interactionAmount = _ZomberaInteractionRippleStrength * step(0.5, _ZomberaRippleClock.w);
    if (rainAmount <= 0.0 && interactionAmount <= 0.0)
        return normalWS;

    float2 rainGradient = float2(0.0, 0.0);
    float2 interactionGradient = float2(0.0, 0.0);

    if (rainAmount > 0.0 && viewDistance < 40.0)
    {
        float rainFade = 1.0 - saturate((viewDistance - 15.0) / 25.0);
        ZomberaRainLayer(worldXZ, 0.55, float2(0.0, 0.0), time, rainAmount, rainFade, rainGradient);
        ZomberaRainLayer(worldXZ, 0.83, float2(0.5, 0.5), time, rainAmount, rainFade, rainGradient);
    }

    if (interactionAmount > 0.0 && viewDistance <= 120.0)
    {
        float lifetime = max(_ZomberaRippleClock.y, 0.0001);
        float waveNumber = 6.2831853 / ZOMBERA_INTERACTION_WAVELENGTH;
        // The source count is in w so the shader can skip the loop entirely when no source is live. The 1.5
        // wavelength gate is per pixel, because most pixels are outside most rings and the loop is 16 sources deep.
        float reach = ZOMBERA_INTERACTION_WAVELENGTH * 1.5;
        float invReach = 1.0 / reach;

        for (int i = 0; i < ZOMBERA_RIPPLE_SOURCE_COUNT; i++)
        {
            float4 source = _ZomberaRipples[i];
            if (source.w <= 0.0)
                continue;

            float age = _ZomberaRippleClock.x - source.z;
            if (age < 0.0 || age > lifetime)
                continue;

            float radius = age * _ZomberaRippleClock.z;
            float distanceFromCentre = distance(worldXZ, source.xy);
            float radial = distanceFromCentre - radius;
            if (abs(radial) > reach)
                continue;

            // The same envelope as rain, so the band reaches zero smoothly at +-reach; its derivative is the
            // second term below, not a finite difference. The height is scaled by the source strength and the age
            // falloff, so the slope is the derivative of that height in metres.
            float envelope = saturate(1.0 - abs(radial) * invReach);
            float inside = 1.0 - step(reach, abs(radial));
            float sine = sin(radial * waveNumber);
            float cosine = cos(radial * waveNumber);
            float slope = (cosine * waveNumber * envelope - sine * sign(radial) * invReach * inside)
                          * ZOMBERA_INTERACTION_RIPPLE_HEIGHT;
            float amplitude = source.w * (1.0 - age / lifetime) * (1.0 - age / lifetime) / (1.0 + radius);
            float2 direction = distanceFromCentre > 0.0001
                ? (worldXZ - source.xy) / distanceFromCentre
                : float2(0.0, 0.0);
            interactionGradient += direction * (slope * amplitude);
        }
    }

    float3 perturbation = float3(-rainGradient.x, 0.0, -rainGradient.y)
                           + float3(-interactionGradient.x, 0.0, -interactionGradient.y);
    return normalize(normalWS + perturbation);
}

#endif // ZOMBERA_WATER_RIPPLES_INCLUDED
