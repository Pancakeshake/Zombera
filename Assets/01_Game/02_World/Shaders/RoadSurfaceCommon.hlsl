// Shared surface construction for Zombera/RoadSurface.
//
// Kept in its own include so the wear model can be tuned (and reasoned about) without touching the
// pass plumbing. See RoadSurface.shader for the UV contract: uv0 is world-tiled, uv1 carries
// (acrossSigned, alongMeters, halfWidthMeters) so wear and markings are placed in METRES from the
// centreline, which is how a real carriageway wears.
#ifndef ZOMBERA_ROAD_SURFACE_COMMON
#define ZOMBERA_ROAD_SURFACE_COMMON

// Packing.hlsl (core) is what defines UnpackNormalScale. URP's SurfaceInput.hlsl also defines it
// transitively, but it hard-declares TEXTURE2D(_BaseMap)/_BumpMap/_EmissionMap, which collides with
// the texture declarations this shader already owns in its HLSLINCLUDE block.
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"

struct RoadSurface
{
    half3 albedo;
    half3 normalTS;
    half  metallic;
    half  smoothness;
    half  occlusion;
};

// ── Noise ────────────────────────────────────────────────────────────────────

half RoadHash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

half RoadValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    half a = RoadHash(i);
    half b = RoadHash(i + float2(1, 0));
    half c = RoadHash(i + float2(0, 1));
    half d = RoadHash(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

/// Three octaves, normalised to 0..1. Used for the large-scale "different batch of asphalt" look.
half RoadFbm(float2 p)
{
    half n = 0;
    half amp = 0.5;
    for (int k = 0; k < 3; k++)
    {
        n += RoadValueNoise(p) * amp;
        p *= 2.13;
        amp *= 0.5;
    }
    return saturate(n * 1.142857); // 1 / (0.5 + 0.25 + 0.125)
}

// ── Wetness ──────────────────────────────────────────────────────────────────

// 0..1 surface wetness that RippleGlobals pushes from the live rain. It stays 0 in menus, edit-mode
// scenes and before the first push, and a wetness of 0 returns the dry road unchanged.
float _ZomberaWetness01;

/// V4 wet asphalt, ported from the V2 shader lab wet rows (accepted at 88); the lab compiles this
/// function from this file. Water fills low spots first and each texel goes dry -> wet, the film's
/// gloss waits for the soak, and WaterBRDF darkens once at road porosity 0.15 on the material mean
/// smoothness 0.42 (Director default 2026-11-29). Returns x = albedo multiplier, y = smoothness,
/// z = how far the normal flattens toward up (a thin film keeps 35% of the grain).
float3 RoadWetness(float2 worldXZ, float wetLevel, float smoothness)
{
    float grain = RoadFbm(worldXZ * 6.0);
    float wetCover = saturate((wetLevel * 1.3 - 0.15 - (0.75 * RoadFbm(worldXZ * 0.8) + 0.25 * grain)) * 16.0);
    float gloss = wetCover * smoothstep(0.4, 1.0, wetLevel);
    float porosity = saturate(((1.0 - 0.42) - 0.5) / 0.15);
    float darken = lerp(1.0, lerp(1.0, 0.2, porosity), wetCover);
    return float3(darken, lerp(smoothness, 0.92, gloss), gloss * 0.65);
}

/// 1 inside a band of half-width `halfWidth` centred on `centre`, falling off over `softness`.
half RoadBand(float x, float centre, float halfWidth, float softness)
{
    return 1.0 - smoothstep(halfWidth, halfWidth + max(0.001, softness), abs(x - centre));
}

/// Painted-line dash pattern along the road.
half RoadDash(float along, float dash, float gap)
{
    float period = max(0.01, dash + gap);
    return step(frac(along / period), saturate(dash / period));
}

// ── Wear layers ──────────────────────────────────────────────────────────────

/// Old repair patches: a sparse grid of rounded rectangles that read as resurfaced sections.
half RoadPatchMask(float2 worldXZ, out half rim)
{
    float2 cellCoord = worldXZ / max(2.0, _PatchSize);
    float2 cell = floor(cellCoord);
    float2 f = frac(cellCoord);
    rim = 0;

    half hasPatch = step(1.0 - _PatchChance, RoadHash(cell));
    if (hasPatch < 0.5) return 0;

    float2 d = abs(f - 0.5);
    half box = 1.0 - smoothstep(0.30, 0.34, max(d.x, d.y));
    rim = (1.0 - smoothstep(0.22, 0.32, max(d.x, d.y))) * (1.0 - box);
    return box;
}

/// Wheel tracks: two polished bands per lane, at metric offsets either side of the centreline.
half RoadWheelTracks(float lateral, float along, float strength)
{
    float absLat = abs(lateral);
    half inner = RoadBand(absLat, _TrackInner, _TrackWidth * 0.5, _TrackSoftness);
    half outer = RoadBand(absLat, _TrackOuter, _TrackWidth * 0.5, _TrackSoftness);

    half track = saturate(inner + outer);
    // Traffic does not polish perfectly evenly; break the bands up along the road.
    half wobble = lerp(0.55, 1.2, RoadValueNoise(float2(along * 0.07, lateral * 0.35)));
    return track * wobble * strength;
}

/// Lane markings, already faded by traffic wear on top of them.
half RoadMarkings(float lateral, float along, float halfWidth, half track, float strength)
{
    float absLat = abs(lateral);
    half marking = 0;

    if (_CenterLineMode > 0.5)
    {
        half cw = _CenterLineWidth * 0.5;
        half centre = 1.0 - smoothstep(cw, cw + 0.09, absLat);
        if (_CenterLineMode > 1.5)
            centre *= RoadDash(along, _DashLength, _DashGap);
        marking += centre;
    }

    float edgeLat = max(0.0, halfWidth - _EdgeLineInset);
    half ew = _EdgeLineWidth * 0.5;
    marking += (1.0 - smoothstep(ew, ew + 0.09, abs(absLat - edgeLat))) * _EdgeLineOpacity;

    marking = saturate(marking);
    // Paint that tyres run over wears away first, and weathering thins the rest.
    half weathering = RoadFbm(along * _MarkingWearScale * 4.0);
    marking *= saturate(1.0 - _MarkingWear * weathering);
    marking *= saturate(1.0 - track * 0.85) * strength;
    return marking;
}

// ── Entry point ──────────────────────────────────────────────────────────────

RoadSurface BuildRoadSurface(float3 positionWS, float2 uv0, float3 uv1)
{
    RoadSurface s;
    float2 worldXZ = positionWS.xz;

    // Some sheets carry their directional pattern along U rather than V - a drainage sidewalk's
    // channels, for instance - and a strip maps U across and V along. Swapping the axes is cheaper
    // and less invasive than changing how every builder emits UVs.
    float2 uvSource = lerp(uv0, uv0.yx, _UvSwizzle);

    float2 baseUV = TRANSFORM_TEX(uvSource, _BaseMap);
    float2 macroUV = worldXZ * _MacroScale;

    half macro = RoadFbm(macroUV);
    half macroB = RoadValueNoise(macroUV * 0.41 + 7.3);

    // Warp the sampling coordinates with low-frequency noise. Blending a second rotated copy breaks
    // the repeat's regularity but both copies are still grids, and on a wide carriageway the eye
    // still finds the seams. Bending the grid into organic curves is what actually removes it.
    float2 warp = float2(RoadValueNoise(worldXZ * _UvWarpScale),
                         RoadValueNoise(worldXZ * _UvWarpScale + 31.7f)) - 0.5f;
    baseUV += warp * (_UvWarp / 4.0f); // _UvWarp is metres; uv0 is world metres / 4

    // ── Base asphalt ─────────────────────────────────────────────────────────
    // A single tiled sheet repeats every few metres and the eye locks onto that grid immediately, so
    // a second copy is sampled on a rotated, differently-scaled UV set and blended in on the macro
    // noise. The two grids do not line up, which is what removes the visible repeat.
    float angle = radians(_Base2Angle);
    float2x2 antiRot = float2x2(cos(angle), -sin(angle), sin(angle), cos(angle));
    float2 baseUV2 = mul(antiRot, baseUV) * _Base2Scale;
    half antiBlend = saturate(macro * 1.5 - 0.25) * _AntiTileStrength;

    half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, baseUV).rgb * _BaseColor.rgb;
    half3 albedoAlt = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, baseUV2).rgb * _BaseColor.rgb;
    albedo = lerp(albedo, albedoAlt, antiBlend);

    half3 arm = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, baseUV).rgb;

    half3 normalA = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, baseUV), _NormalScale);
    half3 normalB = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, baseUV2), _NormalScale);
    half3 normalTS = normalize(lerp(normalA, normalB, antiBlend));

    half roughness = lerp(1.0 - _Smoothness, arm.g, 0.85);
    half occlusion = lerp(1.0, arm.r, _Occlusion);

    // ── Second aggregate layer, masked by macro noise so the 1 m repeat stops reading ──
    float2 detailUV = TRANSFORM_TEX(uvSource, _DetailMap) * _DetailTiling + warp * (_UvWarp / 4.0f);
    half3 detailAlb = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, detailUV).rgb;
    half3 detailN = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap, detailUV), 1.0);
    half detailMask = saturate(macro * 1.7 - 0.35) * _DetailStrength;

    albedo = lerp(albedo, albedo * lerp(half3(1, 1, 1), detailAlb * 2.0, 0.7), detailMask);
    normalTS = normalize(lerp(normalTS, half3(detailN.xy, normalTS.z), detailMask * 0.8));
    roughness = saturate(roughness * lerp(1.0, lerp(0.82, 1.22, detailAlb.g), detailMask * 0.6));

    // ── Macro colour variation: the "not all poured the same day" cue ─────────
    albedo *= lerp(1.0 - _MacroTint, 1.0 + _MacroTint, macroB);
    roughness = saturate(roughness * lerp(0.9, 1.1, macro));

    // ── Old repair patches ───────────────────────────────────────────────────
    half patchRim;
    half patch = RoadPatchMask(worldXZ, patchRim);
    albedo *= lerp(1.0, 1.0 - _PatchDarken, patch);
    albedo *= 1.0 - patchRim * 0.25;                       // dark seam around the repair
    roughness = saturate(roughness + patch * 0.16 - patchRim * 0.10);
    occlusion *= 1.0 - patchRim * 0.12;

    // ── Oil / water staining ─────────────────────────────────────────────────
    half stain = smoothstep(0.52, 0.9, saturate(macro * 0.65 + macroB * 0.5)) * _StainStrength;
    albedo *= lerp(1.0, 1.0 - _StainDarken, stain);
    roughness = lerp(roughness, roughness * 0.55, stain);

    // ── Road-relative wear ───────────────────────────────────────────────────
    float across = _AcrossUv;
    float halfWidth = max(0.5, uv1.z);
    float lateral = uv1.x * halfWidth;
    float along = uv1.y;
    float absLat = abs(lateral);

    half track = RoadWheelTracks(lateral, along, _TrackStrength) * across;
    albedo *= lerp(1.0, 1.0 - _TrackDarken, track);
    roughness = lerp(roughness, roughness * (1.0 - _TrackPolish), track);
    normalTS.xy *= lerp(1.0, 0.55, track);                 // polished smooth by tyres

    // Grit and dirt accumulate against the kerb.
    half edge = smoothstep(halfWidth - _EdgeDirtWidth, halfWidth - _EdgeDirtWidth * 0.15, absLat) * across;
    albedo *= lerp(1.0, 0.62, edge * _EdgeDirtStrength);
    roughness = lerp(roughness, 0.97, edge * _EdgeDirtStrength * 0.7);

    // ── Markings, laid on last so they sit on top of the wear ────────────────
    half marking = RoadMarkings(lateral, along, halfWidth, track, across) * _MarkingOpacity;
    // Paint sprayed over coarse asphalt never reads as one flat tone; letting the macro variation
    // through stops the lines looking like decals laid on top of the road.
    half3 paint = _MarkingColor.rgb * lerp(0.78, 1.12, macro);
    albedo = lerp(albedo, paint, marking);
    roughness = lerp(roughness, 0.5, marking);

    s.albedo = albedo;
    s.normalTS = normalize(normalTS);
    // Mask map packs AO/roughness/metallic as R/G/B when it comes from an ARM texture, but a
    // sidewalk sheet ships them as separate greyscale maps, so the metallic term is scalable and
    // the material points _MaskMap at whichever single map it actually has.
    s.metallic = arm.b * _MetallicScale;
    s.smoothness = saturate(1.0 - roughness);
    s.occlusion = saturate(occlusion);
    return s;
}

#endif // ZOMBERA_ROAD_SURFACE_COMMON
