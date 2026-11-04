#ifndef ZOMBERA_INFECTED_SKIN_INCLUDED
#define ZOMBERA_INFECTED_SKIN_INCLUDED

#ifdef ZOMBERA_INFECTED_SURFACE

// Global pulse driver, outside the material CBUFFER. Unset reads as zero.
// Scoped to the feature so the mask-off compile is byte-identical to UMA:
// a loose global shifts _LightDirection in the $Globals packing.
float _ZomberaInfectedPulse;

// Integer-only hashing. sin-based hashes band at large inputs (World Lab finding).
uint3 ZomberaPcg3d(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v;
}

float ZomberaLattice(int3 cell, uint seed)
{
    uint3 hashed = ZomberaPcg3d(
        asuint(cell) + uint3(seed, seed * 747796405u + 2891336453u, seed ^ 0x9E3779B9u));
    return float(hashed.x) * (1.0 / 4294967296.0);
}

// Trilinear value noise on an integer lattice, all corner values from pcg3d.
float ZomberaNoise(float3 p, uint seed)
{
    float3 base = floor(p);
    int3 cell = (int3)base;
    float3 f = p - base;
    float3 w = f * f * (3.0 - 2.0 * f);

    float n000 = ZomberaLattice(cell + int3(0, 0, 0), seed);
    float n100 = ZomberaLattice(cell + int3(1, 0, 0), seed);
    float n010 = ZomberaLattice(cell + int3(0, 1, 0), seed);
    float n110 = ZomberaLattice(cell + int3(1, 1, 0), seed);
    float n001 = ZomberaLattice(cell + int3(0, 0, 1), seed);
    float n101 = ZomberaLattice(cell + int3(1, 0, 1), seed);
    float n011 = ZomberaLattice(cell + int3(0, 1, 1), seed);
    float n111 = ZomberaLattice(cell + int3(1, 1, 1), seed);

    float x00 = lerp(n000, n100, w.x);
    float x10 = lerp(n010, n110, w.x);
    float x01 = lerp(n001, n101, w.x);
    float x11 = lerp(n011, n111, w.x);
    return lerp(lerp(x00, x10, w.y), lerp(x01, x11, w.y), w.z);
}

// Rotate the albedo around the grey axis by a tiny seed-derived angle.
float3 ZomberaHueRotate(float3 color, float angle)
{
    float sinAngle;
    float cosAngle;
    sincos(angle, sinAngle, cosAngle);
    const float3 axis = float3(0.577350269, 0.577350269, 0.577350269);
    return color * cosAngle
        + cross(axis, color) * sinAngle
        + axis * dot(axis, color) * (1.0 - cosAngle);
}

#endif

// Empty when ZOMBERA_INFECTED_SURFACE is undefined: the mask path costs nothing.
void Ext_InfectedSkin(inout Surface o, ShaderData d)
{
#ifdef ZOMBERA_INFECTED_SURFACE
    float mask = SAMPLE_TEXTURE2D(_InfectedMask, sampler_InfectedMask, d.texcoord0.xy).r;
    if (mask <= 0.0) return;

    uint seed = asuint((int)_InfectedSeed);
    uint3 seedBits = ZomberaPcg3d(uint3(seed, seed ^ 0x9E3779B9u, 0x85EBCA6Bu));
    float seedHash = float(seedBits.x) * (1.0 / 4294967296.0);
    float3 seedOffset = (float3(seedBits) * (1.0 / 4294967296.0) - 0.5) * 40.0;

    // Bind-pose object space from TEXCOORD2, never post-skinning positions.
    float3 p = d.texcoord2.xyz + seedOffset;

    float veinA = ZomberaNoise(p * _VeinScale, seed);
    float veinB = ZomberaNoise(p * (_VeinScale * 2.07) + 11.3, seed ^ 0x51u);
    float ridgeA = 1.0 - abs(2.0 * veinA - 1.0);
    float ridgeB = 1.0 - abs(2.0 * veinB - 1.0);
    // Gain 1.4 keeps the pow(...,6) ridge sharp but lifts the two-octave mix
    // out of the floor: without it most mask=1 skin changed by only 1-2 levels.
    float veins = pow(saturate(1.4 * (0.62 * ridgeA + 0.38 * ridgeB)), 6.0);

    float bruise = smoothstep(0.55, 0.8, ZomberaNoise(p * _BruiseScale, seed ^ 0x2Bu));
    float wounds = smoothstep(0.78, 0.86, ZomberaNoise(p * _WoundScale + 5.1, seed ^ 0x77u));

    float3 albedo = o.Albedo;
    albedo = lerp(albedo, _VeinColor.rgb, _VeinStrength * veins * mask);
    albedo = lerp(albedo, _BruiseColor.rgb, _BruiseStrength * bruise * mask);
    albedo = lerp(albedo, _WoundColor.rgb, _WoundStrength * wounds * mask);

    float hueAngle = (seedHash - 0.5) * 2.0 * _HueJitter * mask;
    o.Albedo = ZomberaHueRotate(albedo, hueAngle);

    o.Smoothness = saturate(
        o.Smoothness + _WetSheen * mask * max(wounds, 0.35 * veins));
    o.Emission += _VeinColor.rgb * veins * mask * _PulseStrength * _ZomberaInfectedPulse;
#endif
}

#endif
