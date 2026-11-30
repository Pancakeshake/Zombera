/* microsplat-shadows.js - Reusable WebGL2 9-tap PCFSoftShadowMap GLSL sampling snippets
   so custom MicroSplat terrain, asphalt road, and concrete lot shaders receive crisp
   real-time directional sun shadows from buildings, trees, fences, vehicles, and actors. */

export const SHADOW_PARS_VERT = `
  uniform mat4 uShadowMatrix;
  varying vec4 vShadowCoord;
`;

export const SHADOW_VERT = `
  vShadowCoord = uShadowMatrix * wp;
`;

export const SHADOW_PARS_FRAG = `
  #include <packing>
  uniform sampler2D uShadowMap;
  uniform float uHasShadow;
  uniform float uShadowBias;
  uniform float uShadowTexel;
  uniform float uShadowStrength;
  varying vec4 vShadowCoord;

  float shadowCmp(vec2 uv, float cmpZ) {
    return step(cmpZ, unpackRGBAToDepth(texture2D(uShadowMap, uv)));
  }

  float sampleSunShadow(vec3 worldN, vec3 sunDir) {
    if (uHasShadow < 0.5) return 1.0;
    vec3 sc = vShadowCoord.xyz / max(vShadowCoord.w, 0.0001);
    if (sc.x <= 0.01 || sc.x >= 0.99 || sc.y <= 0.01 || sc.y >= 0.99 || sc.z <= 0.0 || sc.z >= 1.0) return 1.0;
    float edgeFade = smoothstep(0.01, 0.11, min(min(sc.x, 1.0 - sc.x), min(sc.y, 1.0 - sc.y)));
    float ndl = max(dot(worldN, sunDir), 0.0);
    float bias = uShadowBias + (1.0 - ndl) * 0.0012;
    float cmpZ = sc.z - bias;
    float t = uShadowTexel * 1.45;
    float sum = 0.0;
    sum += shadowCmp(sc.xy + vec2(-t, -t), cmpZ);
    sum += shadowCmp(sc.xy + vec2(0.0, -t), cmpZ);
    sum += shadowCmp(sc.xy + vec2(t, -t), cmpZ);
    sum += shadowCmp(sc.xy + vec2(-t, 0.0), cmpZ);
    sum += shadowCmp(sc.xy, cmpZ);
    sum += shadowCmp(sc.xy + vec2(t, 0.0), cmpZ);
    sum += shadowCmp(sc.xy + vec2(-t, t), cmpZ);
    sum += shadowCmp(sc.xy + vec2(0.0, t), cmpZ);
    sum += shadowCmp(sc.xy + vec2(t, t), cmpZ);
    float lit = sum / 9.0;
    return mix(1.0, mix(1.0 - uShadowStrength, 1.0, lit), edgeFade);
  }
`;

