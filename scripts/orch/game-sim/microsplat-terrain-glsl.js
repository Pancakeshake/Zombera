/* microsplat-terrain-glsl.js - GLSL shader programs for Zombera's Unity MicroSplat terrain
   (with slope-aware triplanar world-space cliff/rock projection, geological strata,
   fracture crevices, anti-aliased screen-space bump relief, and organic grass-to-rock blend)
   and cast-concrete/asphalt surface shaders with triplanar retaining-wall projection. */

import { SHADOW_PARS_VERT, SHADOW_VERT, SHADOW_PARS_FRAG } from './microsplat-shadows.js';

export const TERRAIN_VERT = `
  #include <common>
  #include <logdepthbuf_pars_vertex>
  ${SHADOW_PARS_VERT}
  varying vec3 vWorldPos;
  varying vec3 vWorldNorm;
  varying vec2 vMacroUv;
  varying vec3 vVertCol;
  void main() {
    vec4 wp = modelMatrix * vec4(position, 1.0);
    vWorldPos = wp.xyz;
    vWorldNorm = normalize(mat3(modelMatrix) * normal);
    vMacroUv = uv;
    vVertCol = color;
    ${SHADOW_VERT}
    gl_Position = projectionMatrix * viewMatrix * wp;
    #include <logdepthbuf_vertex>
  }
`;

export const TERRAIN_FRAG = `
  #include <common>
  #include <logdepthbuf_pars_fragment>
  ${SHADOW_PARS_FRAG}
  uniform sampler2D uGrassGreen;
  uniform sampler2D uGrassYellow;
  uniform sampler2D uDirt;
  uniform sampler2D uSand;
  uniform sampler2D uCliffBright;
  uniform sampler2D uCliffDark;
  uniform sampler2D uSnow;
  uniform sampler2D uMacroMap;
  uniform float uHasMacro;
  uniform float uSeaLevel;
  uniform float uMinY;
  uniform float uMaxY;
  uniform float uTileScale;
  uniform float uWetness;
  uniform float uSnowCover;
  uniform vec3 uSunDir;
  uniform vec3 uSunColor;
  uniform vec3 uSkyAmbient;
  uniform vec3 uGroundAmbient;
  uniform vec3 uFogColor;
  uniform float uFogDensity;
  uniform float uFogHeightFalloff;

  varying vec3 vWorldPos;
  varying vec3 vWorldNorm;
  varying vec2 vMacroUv;
  varying vec3 vVertCol;

  float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
  }
  float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i), b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0)), d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
  }
  float fbm(vec2 p) {
    return vnoise(p) * 0.58 + vnoise(p * 2.13 + 17.3) * 0.28 + vnoise(p * 4.41 + 5.7) * 0.14;
  }

  float hash31(vec3 p) {
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.x + p.y) * p.z);
  }
  float vnoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float n000 = hash31(i), n100 = hash31(i + vec3(1.0, 0.0, 0.0));
    float n010 = hash31(i + vec3(0.0, 1.0, 0.0)), n110 = hash31(i + vec3(1.0, 1.0, 0.0));
    float n001 = hash31(i + vec3(0.0, 0.0, 1.0)), n101 = hash31(i + vec3(1.0, 0.0, 1.0));
    float n011 = hash31(i + vec3(0.0, 1.0, 1.0)), n111 = hash31(i + vec3(1.0, 1.0, 1.0));
    float nx00 = mix(n000, n100, f.x), nx10 = mix(n010, n110, f.x);
    float nx01 = mix(n001, n101, f.x), nx11 = mix(n011, n111, f.x);
    return mix(mix(nx00, nx10, f.y), mix(nx01, nx11, f.y), f.z);
  }
  float fbm3(vec3 p) {
    return vnoise3(p) * 0.56 + vnoise3(p * 2.07 + vec3(13.7, 29.1, 7.3)) * 0.29
         + vnoise3(p * 4.21 + vec3(5.3, 19.7, 41.2)) * 0.15;
  }

  vec3 triWeights(vec3 n) {
    vec3 w = abs(n) + vec3(0.001);
    w = w * w * w;
    return w / (w.x + w.y + w.z);
  }

  // Dual-octave cross-rotated anti-tiling sampler (+31 deg and -47 deg) eliminating both
  // tile grids and directional horizontal rock-ledge streaks at all camera distances.
  vec3 sampleRotPlane(sampler2D tex, vec2 uvCoords, float invTile, float distBlend, float isoMix) {
    vec2 uvA = vec2(uvCoords.x * 0.8572 - uvCoords.y * 0.5150, uvCoords.x * 0.5150 + uvCoords.y * 0.8572) * invTile;
    vec2 uvB = vec2(uvCoords.x * 0.6820 + uvCoords.y * 0.7314, -uvCoords.x * 0.7314 + uvCoords.y * 0.6820) * (invTile * 0.36);
    vec3 cA = texture2D(tex, uvA).rgb;
    vec3 cB = texture2D(tex, uvB).rgb;
    float blend = clamp(mix(distBlend * 0.58, 0.42 + distBlend * 0.24, isoMix), 0.0, 0.74);
    return mix(cA, cB, blend);
  }

  // True 3D isotropic triplanar sampler (pow-3 normal weighted across XY, XZ, ZY) with
  // cross-rotated dual octaves and optional 3D domain warp to eradicate horizontal/vertical banding.
  vec3 sampleIsoTriplanar(sampler2D tex, vec3 wp, vec3 n, float invTile, float distBlend, float isoMix) {
    vec3 tw = triWeights(n);
    vec3 acc = vec3(0.0);
    if (tw.y > 0.02) acc += sampleRotPlane(tex, wp.xz, invTile, distBlend, isoMix) * tw.y;
    if (tw.x > 0.02) acc += sampleRotPlane(tex, wp.zy, invTile, distBlend, isoMix) * tw.x;
    if (tw.z > 0.02) acc += sampleRotPlane(tex, wp.xy, invTile, distBlend, isoMix) * tw.z;
    return acc;
  }

  // Dual-scale un-blurred rock plane sampler preserving crisp ledge/fracture detail at all distances
  vec3 sampleRockPlane(sampler2D tex, vec2 uvCoords, float invTile, float distBlend, vec2 offsetB) {
    vec2 uvA = uvCoords * invTile;
    vec2 uvB = uvCoords * (invTile * 0.44) + offsetB;
    vec3 cA = texture2D(tex, uvA).rgb;
    vec3 cB = texture2D(tex, uvB).rgb;
    float wB = mix(0.24, 0.46, distBlend);
    vec3 blended = mix(cA, cB, wB);
    vec3 meanCol = mix(cB, blended, 0.5);
    return clamp(blended + (cA - meanCol) * (0.28 * (1.0 - distBlend * 0.45)), 0.0, 1.0);
  }

  // Slope-aware world-space triplanar cliff sampler: projects XY + ZY blended by abs(n.xz)^3
  // at consistent world scale (with vertical strata compensation y * 1.42 so 30-75 deg slopes
  // never stretch top-down XZ UVs), transitioning smoothly to XZ only on flatter rock shelves.
  vec3 sampleCliffTriplanar(sampler2D tex, vec3 wp, vec3 n, float strataWarp, float invTile, float distBlend, vec2 offsetB) {
    float sideW = smoothstep(0.935, 0.755, n.y);
    float topW = 1.0 - sideW;
    vec3 acc = vec3(0.0);
    if (topW > 0.005) {
      acc += sampleRockPlane(tex, wp.xz + vec2(strataWarp * 0.35, -strataWarp * 0.25), invTile * 0.92, distBlend, offsetB) * topW;
    }
    if (sideW > 0.005) {
      vec2 ha = abs(n.xz) + vec2(0.0001);
      vec2 sw = ha * ha * ha;
      sw /= (sw.x + sw.y);
      float yCoord = (wp.y + strataWarp) * 1.42;
      vec3 sideCol = vec3(0.0);
      if (sw.x > 0.005) sideCol += sampleRockPlane(tex, vec2(wp.z, yCoord), invTile, distBlend, offsetB) * sw.x;
      if (sw.y > 0.005) sideCol += sampleRockPlane(tex, vec2(wp.x + 17.3, yCoord), invTile, distBlend, offsetB) * sw.y;
      acc += sideCol * sideW;
    }
    return acc;
  }

  // Slope-aware triplanar soil/scree sampler so hillside transition earth stays crisp without stretching
  vec3 sampleDirtSlopeTriplanar(sampler2D tex, vec3 wp, vec3 n, float invTile, float distBlend) {
    float sideW = smoothstep(0.935, 0.755, n.y);
    float topW = 1.0 - sideW;
    vec3 acc = vec3(0.0);
    if (topW > 0.005) acc += sampleRotPlane(tex, wp.xz, invTile, distBlend, 0.35) * topW;
    if (sideW > 0.005) {
      vec2 ha = abs(n.xz) + vec2(0.0001);
      vec2 sw = ha * ha * ha;
      sw /= (sw.x + sw.y);
      float yCoord = wp.y * 1.42;
      vec3 sideCol = vec3(0.0);
      if (sw.x > 0.005) sideCol += sampleRockPlane(tex, vec2(wp.z, yCoord), invTile, distBlend, vec2(0.29, 0.53)) * sw.x;
      if (sw.y > 0.005) sideCol += sampleRockPlane(tex, vec2(wp.x + 11.7, yCoord), invTile, distBlend, vec2(0.29, 0.53)) * sw.y;
      acc += sideCol * sideW;
    }
    return acc;
  }

  void main() {
    vec3 n = normalize(vWorldNorm);
    vec3 toCam = cameraPosition - vWorldPos;
    float camDist = length(toCam);
    vec3 viewDir = toCam / max(camDist, 0.001);
    float distBlend = smoothstep(26.0, 210.0, camDist);

    float invTile = 1.0 / max(uTileScale, 2.0);
    float slope = 1.0 - clamp(n.y, 0.0, 1.0);
    float hAboveSea = vWorldPos.y - uSeaLevel;
    float hNorm = clamp((vWorldPos.y - uMinY) / max(uMaxY - uMinY, 1.0), 0.0, 1.0);

    // Pure 3D world-space multi-scale noise + fine stone micro-grain
    float macroN = fbm3(vWorldPos * 0.014);
    float midN = fbm3(vWorldPos * 0.048 + vec3(11.3, 5.7, 23.1));
    float detailN = fbm3(vWorldPos * 0.135 + vec3(3.1, 17.9, 9.4));
    float rockGrain = vnoise3(vWorldPos * 0.85 + vec3(4.2, 9.7, 1.8));
    vec3 macroCol = uHasMacro > 0.5 ? texture2D(uMacroMap, vMacroUv).rgb : vVertCol;

    // Undulating horizontal geological rock strata + recessed bedding seams + steep 3D fracture joints
    float strataWarp = (macroN - 0.5) * 3.2 + (midN - 0.5) * 0.85;
    float strataY = vWorldPos.y + strataWarp;
    float bedMajor = vnoise(vec2(strataY * 0.24, macroN * 2.2 + 3.1));
    float bedMinor = vnoise(vec2(strataY * 0.68 + 11.4, midN * 2.8 + 7.7));
    float strataVal = bedMajor * 0.62 + bedMinor * 0.38;
    float bedSeam = clamp(
      smoothstep(0.18, 0.02, abs(bedMinor - 0.5)) * 0.55 +
      smoothstep(0.14, 0.015, abs(bedMajor - 0.48)) * 0.45,
      0.0, 1.0
    );
    float jRaw1 = abs(vnoise3(vWorldPos * vec3(0.085, 0.042, 0.085) + vec3(7.1, 2.3, 15.9)) * 2.0 - 1.0);
    float jRaw2 = abs(vnoise3(vWorldPos * vec3(0.21, 0.12, 0.21) + vec3(23.4, 11.7, 5.2)) * 2.0 - 1.0);
    float jointCrack = clamp(
      smoothstep(0.26, 0.03, jRaw1) * 0.70 +
      smoothstep(0.22, 0.02, jRaw2) * 0.45,
      0.0, 1.0
    );
    float rockCrevice = clamp(jointCrack * 0.68 + bedSeam * 0.48, 0.0, 1.0);

    // Sample real Unity MicroSplat layers (slope-aware world-scale triplanar for cliffs & scree)
    vec3 cGrassG = sampleIsoTriplanar(uGrassGreen, vWorldPos, n, invTile, distBlend, 0.15);
    vec3 cGrassY = sampleIsoTriplanar(uGrassYellow, vWorldPos, n, invTile, distBlend, 0.25);
    vec3 cDirt = sampleDirtSlopeTriplanar(uDirt, vWorldPos, n, invTile * 1.35, distBlend);
    vec3 cSand = sampleRotPlane(uSand, vWorldPos.xz, invTile, distBlend, 0.10);
    vec3 cCliffB = sampleCliffTriplanar(uCliffBright, vWorldPos, n, strataWarp, invTile * 1.75, distBlend, vec2(0.37, 0.19));
    vec3 cCliffD = sampleCliffTriplanar(uCliffDark, vWorldPos, n, strataWarp * 0.75, invTile * 1.55, distBlend, vec2(0.61, 0.43));
    vec3 cSnow = sampleRotPlane(uSnow, vWorldPos.xz, invTile * 0.9, distBlend, 0.15);

    // Height-blended geological outcrop slope modulation: hard protruding strata emerge cleanly
    // through grass/scree while retaining lush green grass on gentler shelves & at the slope toe.
    float cliffLum = dot(mix(cCliffD * 1.55, cCliffB * 0.80, 0.58), vec3(0.299, 0.587, 0.114));
    float rockOutcrop = (strataVal - 0.5) * 0.052 + (midN - 0.5) * 0.044 + (detailN - 0.5) * 0.026
                      + (cliffLum - 0.13) * 0.18 - rockCrevice * 0.028;
    float slopeGate = smoothstep(0.045, 0.110, slope);
    float effSlope = slope + rockOutcrop * slopeGate;
    float rockMask = smoothstep(0.105, 0.168, effSlope);
    float deepRockMask = smoothstep(0.175, 0.300, effSlope + (detailN - 0.5) * 0.035);
    // Narrow earthy scree collar only along the grass-to-rock rim (eliminates broad brown streaks on cliffs)
    float screeEdge = smoothstep(0.068, 0.118, effSlope) * (1.0 - smoothstep(0.135, 0.215, effSlope));

    // Biome + elevation + slope splat weights (lush green on gentle shelves & toe, narrow textured scree collar)
    float macroDry = mix((macroCol.r - macroCol.g) * 1.6, 0.0, clamp(screeEdge + rockMask, 0.0, 1.0));
    float dryFactor = smoothstep(0.32, 0.72, macroN * 0.78 + macroDry);
    float dirtMask = smoothstep(0.60, 0.85, detailN) * 0.32 + screeEdge * 0.68;
    vec3 grassMix = mix(cGrassG, cGrassY, dryFactor);
    vec3 screeEarth = cDirt * vec3(0.90, 0.80, 0.66);
    vec3 hillEarth = mix(screeEarth, cCliffB * vec3(0.76, 0.71, 0.63), 0.34);
    vec3 ground = mix(grassMix, hillEarth, clamp(dirtMask, 0.0, 0.82));

    // Coastal beach sand + organic per-pixel wet-sand & shallow-turquoise-shoal shoreline transition
    float shoreWave = (fbm(vWorldPos.xz * 0.024) - 0.5) * 0.65
                    + (fbm(vWorldPos.xz * 0.072 + vec2(9.1, 4.3)) - 0.5) * 0.28
                    + (detailN - 0.5) * 0.16;
    float shoreH = hAboveSea + shoreWave;
    float beachSpan = mix(1.45, 3.85, smoothstep(0.16, 0.032, slope))
                    + (macroN - 0.5) * 1.45 + (midN - 0.5) * 0.90;
    float sandMask = 1.0 - smoothstep(0.55, max(1.35, beachSpan), shoreH);
    float drySandT = smoothstep(-0.35, 0.9, shoreH);
    float shoalT = 1.0 - smoothstep(-1.8, 0.28, shoreH);
    vec3 beachCol = mix(cSand * vec3(0.55, 0.54, 0.51), cSand, drySandT);
    beachCol = mix(beachCol, vec3(0.11, 0.35, 0.43), shoalT * 0.84);
    float surfBand = smoothstep(-0.22, 0.06, shoreH) * (1.0 - smoothstep(0.06, 0.34, shoreH));
    beachCol = mix(beachCol, vec3(0.76, 0.84, 0.86), surfBand * 0.22 * clamp(1.0 - slope * 2.5, 0.0, 1.0));
    ground = mix(ground, beachCol, clamp(sandMask, 0.0, 1.0));

    // Stratified fractured granite/slate cliff rock with crevice sediment darkening & micro-grain
    vec3 cliffBSharp = clamp((cCliffB - vec3(0.20)) * 1.38 + vec3(0.20), 0.03, 0.95);
    vec3 cliffDSharp = clamp((cCliffD - vec3(0.048)) * 1.45 + vec3(0.048), 0.012, 0.65);
    vec3 warmGranite = cliffBSharp * vec3(0.84, 0.79, 0.71);
    vec3 slateRock = cliffDSharp * vec3(1.62, 1.59, 1.55);
    float bedTone = smoothstep(0.22, 0.78, strataVal);
    vec3 strataTint = mix(vec3(0.84, 0.86, 0.89), vec3(1.12, 1.04, 0.92), bedTone);
    vec3 rockBase = mix(
      slateRock,
      warmGranite,
      clamp(0.42 + bedTone * 0.34 + (midN - 0.5) * 0.18 - deepRockMask * 0.16, 0.12, 0.88)
    ) * strataTint;
    float sedimentAmt = clamp(
      rockCrevice * 0.45 + (1.0 - deepRockMask) * smoothstep(0.55, 0.88, 1.0 - strataVal) * 0.28,
      0.0, 0.52
    );
    vec3 sedimentCol = mix(screeEarth * 0.62, slateRock * 0.72, 0.48);
    rockBase = mix(rockBase, sedimentCol, sedimentAmt);
    float shelfMoss = smoothstep(0.77, 0.87, n.y) * smoothstep(0.42, 0.78, bedMinor)
                    * (1.0 - deepRockMask) * (1.0 - clamp(sandMask, 0.0, 1.0) * 0.8) * 0.36;
    rockBase = mix(rockBase, grassMix * 0.82, shelfMoss);
    float grainVar = mix(0.91, 1.09, rockGrain);
    float creviceAO = mix(1.07, 0.52, rockCrevice) * mix(0.86, 1.12, detailN) * (0.91 + 0.18 * macroN);
    vec3 screeRock = rockBase * creviceAO * mix(grainVar, 1.0, distBlend * 0.65);
    float cliffMask = rockMask;
    vec3 albedo = mix(ground, screeRock, cliffMask);

    // Subtle macro terrain.png tint on flat terrain; faded out on steep cuts so planar map never bands
    float slopeFade = clamp(screeEdge * 0.65 + cliffMask, 0.0, 1.0);
    vec3 macroTint = mix(vec3(1.0), clamp(macroCol * 1.38, 0.58, 1.28), mix(0.32, 0.03, slopeFade));
    albedo *= macroTint;

    // Alpine + Enviro weather snow accumulation on upward-facing surfaces
    float alpineSnow = smoothstep(0.74, 0.92, hNorm) * smoothstep(0.48, 0.75, n.y);
    float weatherSnow = uSnowCover * smoothstep(0.38, 0.78, n.y) * smoothstep(0.18, 0.58, macroN + uSnowCover * 0.65);
    float snowAmt = clamp(max(alpineSnow, weatherSnow), 0.0, 1.0);
    albedo = mix(albedo, cSnow * 0.78, snowAmt);

    // Anti-aliased Mikkelsen screen-space bump relief (world-meter surface gradient)
    float lum = dot(albedo, vec3(0.299, 0.587, 0.114));
    vec3 dpdx = dFdx(vWorldPos);
    vec3 dpdy = dFdy(vWorldPos);
    float pxSize = max(length(dpdx), length(dpdy));
    float microFade = 1.0 - smoothstep(0.16, 0.55, pxSize);
    float midFade = 1.0 - smoothstep(0.85, 2.80, pxSize);
    float groundLum = dot(ground, vec3(0.299, 0.587, 0.114));
    float rockHeight = (cliffLum * 0.62 + strataVal * 0.30 - rockCrevice * 0.38) * midFade
                     + (rockGrain - 0.5) * 0.09 * microFade;
    float groundHeight = groundLum * 0.10 * microFade;
    float bumpH = mix(groundHeight, rockHeight, cliffMask) * (1.0 - snowAmt * 0.75);
    vec3 r1 = cross(dpdy, n);
    vec3 r2 = cross(n, dpdx);
    float det = dot(dpdx, r1);
    float dhdx = dFdx(bumpH);
    float dhdy = dFdy(bumpH);
    vec3 surfGrad = vec3(0.0);
    if (abs(det) > 1e-6) {
      surfGrad = (dhdx * r1 + dhdy * r2) / det;
    }
    surfGrad *= mix(0.45, 1.38, cliffMask);
    float maxGrad = mix(0.28, 0.88, cliffMask);
    float gLen = length(surfGrad);
    if (gLen > maxGrad) surfGrad *= maxGrad / gLen;
    vec3 bumpN = normalize(n - surfGrad);

    // Enviro Rain wetness darkening + subtle puddles only in flat basins
    float puddleNoise = fbm(vWorldPos.xz * 0.14);
    float puddle = smoothstep(0.62, 0.74, puddleNoise) * uWetness * smoothstep(0.032, 0.004, slope) * (1.0 - snowAmt);
    float shoreWet = (1.0 - drySandT) * clamp(sandMask, 0.0, 1.0) * smoothstep(0.32, 0.04, slope);
    albedo *= mix(1.0, 0.58, uWetness * 0.72 + puddle * 0.28);

    vec3 effN = mix(bumpN, vec3(0.0, 1.0, 0.0), max(puddle * 0.85, shoreWet * 0.35));
    float ndl = max(dot(effN, uSunDir), 0.0);
    float sunVis = sampleSunShadow(n, uSunDir);
    float rockAmbientAO = mix(1.0, mix(1.04, 0.62, rockCrevice), cliffMask);
    float microShadow = mix(0.72, 1.08, smoothstep(0.12, 0.88, lum)) * rockAmbientAO;
    vec3 hemiCol = mix(uGroundAmbient, uSkyAmbient, effN.y * 0.5 + 0.5);
    vec3 lit = albedo * (hemiCol * microShadow + uSunColor * ndl * sunVis * (0.88 - puddle * 0.14));

    // Wet specular + subtle sky reflection in flat puddles and wet shoreline swash
    vec3 halfV = normalize(uSunDir + viewDir);
    float specPow = mix(20.0, 110.0, max(puddle, shoreWet * 0.6));
    float specStr = mix(0.03, 0.36, max(max(uWetness * 0.28, puddle), shoreWet * 0.42));
    float spec = pow(max(dot(effN, halfV), 0.0), specPow) * specStr * sunVis;
    float fresnel = pow(1.0 - max(dot(effN, viewDir), 0.0), 4.0) * max(puddle, shoreWet * 0.3) * 0.32;
    lit += uSunColor * spec + uSkyAmbient * fresnel;

    // Enviro height-aware FogExp2 matching Three.js scene.fog
    float heightAtten = exp(-max(0.0, vWorldPos.y - uSeaLevel) * uFogHeightFalloff);
    float fd = camDist * uFogDensity * mix(0.55, 1.0, heightAtten);
    float fogFactor = 1.0 - exp(-(fd * fd));
    vec3 finalCol = mix(lit, uFogColor, clamp(fogFactor, 0.0, 0.96));

    gl_FragColor = vec4(finalCol, 1.0);
    #include <logdepthbuf_fragment>
    #include <tonemapping_fragment>
    #include <colorspace_fragment>
  }
`;

export const SURFACE_VERT = `
  #include <common>
  #include <logdepthbuf_pars_vertex>
  ${SHADOW_PARS_VERT}
  varying vec3 vWorldPos;
  varying vec3 vWorldNorm;
  varying vec3 vVertCol;
  void main() {
    vec4 wp = modelMatrix * vec4(position, 1.0);
    vWorldPos = wp.xyz;
    vWorldNorm = normalize(mat3(modelMatrix) * normal);
    vVertCol = color;
    ${SHADOW_VERT}
    gl_Position = projectionMatrix * viewMatrix * wp;
    #include <logdepthbuf_vertex>
  }
`;

export const SURFACE_FRAG = `
  #include <common>
  #include <logdepthbuf_pars_fragment>
  ${SHADOW_PARS_FRAG}
  uniform sampler2D uAlbedo;
  uniform float uTileSize;
  uniform float uTexBlend;
  uniform float uWetness;
  uniform float uSnowCover;
  uniform vec3 uSunDir;
  uniform vec3 uSunColor;
  uniform vec3 uSkyAmbient;
  uniform vec3 uGroundAmbient;
  uniform vec3 uFogColor;
  uniform float uFogDensity;
  uniform float uSeaLevel;
  uniform float uFogHeightFalloff;

  varying vec3 vWorldPos;
  varying vec3 vWorldNorm;
  varying vec3 vVertCol;

  void main() {
    vec3 n = normalize(vWorldNorm);
    vec3 toCam = cameraPosition - vWorldPos;
    float camDist = length(toCam);
    vec3 viewDir = toCam / max(camDist, 0.001);

    float invNear = 1.0 / max(uTileSize, 0.5);
    float invFine = 1.0 / max(uTileSize * 0.34, 0.25);
    vec3 texNear = texture2D(uAlbedo, vWorldPos.xz * invNear).rgb;
    vec3 texFine = texture2D(uAlbedo, vWorldPos.xz * invFine).rgb;
    float wallSide = smoothstep(0.45, 0.78, length(n.xz));
    if (wallSide > 0.001) {
      vec2 a = abs(n.xz) + vec2(0.001);
      vec2 sw = a * a;
      sw *= sw;
      sw /= (sw.x + sw.y);
      vec3 sNear = texture2D(uAlbedo, vWorldPos.zy * invNear).rgb * sw.x + texture2D(uAlbedo, vWorldPos.xy * invNear).rgb * sw.y;
      vec3 sFine = texture2D(uAlbedo, vWorldPos.zy * invFine).rgb * sw.x + texture2D(uAlbedo, vWorldPos.xy * invFine).rgb * sw.y;
      texNear = mix(texNear, sNear, wallSide);
      texFine = mix(texFine, sFine, wallSide);
    }
    vec3 texC = mix(texNear, texFine, 0.45);
    float vLum = dot(vVertCol, vec3(0.299, 0.587, 0.114));
    // Preserve bright yellow/white lane markings & lighter concrete curbs/retaining walls while giving asphalt rich grain
    float markingMask = smoothstep(0.68, 0.85, vLum);
    float asphaltMask = 1.0 - smoothstep(0.32, 0.54, vLum);
    vec3 crispTex = clamp((texC - 0.5) * 1.45 + 0.5, 0.08, 1.0);
    vec3 asphaltCol = mix(crispTex * 0.36, vVertCol * crispTex * 1.12, 0.38);
    vec3 concreteCol = mix(vVertCol, crispTex * 0.88, 0.52);
    vec3 texturedRoad = mix(concreteCol, asphaltCol, asphaltMask);
    vec3 base = mix(mix(vVertCol, texturedRoad, uTexBlend), vVertCol, markingMask * 0.92);
    base = mix(base, vec3(0.78, 0.82, 0.88), uSnowCover * 0.42 * smoothstep(0.5, 0.9, n.y));
    base *= mix(1.0, 0.58, uWetness * 0.78);

    float ndl = max(dot(n, uSunDir), 0.0);
    float sunVis = sampleSunShadow(n, uSunDir);
    vec3 hemiCol = mix(uGroundAmbient, uSkyAmbient, n.y * 0.5 + 0.5);
    vec3 lit = base * (hemiCol + uSunColor * ndl * sunVis * 0.88);

    vec3 halfV = normalize(uSunDir + viewDir);
    float spec = pow(max(dot(n, halfV), 0.0), mix(16.0, 72.0, uWetness)) * (0.04 + uWetness * 0.45) * sunVis;
    float fresnel = pow(1.0 - max(dot(n, viewDir), 0.0), 4.0) * uWetness * 0.35;
    lit += uSunColor * spec + uSkyAmbient * fresnel;

    float heightAtten = exp(-max(0.0, vWorldPos.y - uSeaLevel) * uFogHeightFalloff);
    float fd = camDist * uFogDensity * mix(0.55, 1.0, heightAtten);
    float fogFactor = 1.0 - exp(-(fd * fd));
    gl_FragColor = vec4(mix(lit, uFogColor, clamp(fogFactor, 0.0, 0.96)), 1.0);
    #include <logdepthbuf_fragment>
    #include <tonemapping_fragment>
    #include <colorspace_fragment>
  }
`;
