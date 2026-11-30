/* road-ribbon-cutout.js - World-wide LOD2 road ribbon cutout & distance-clearance shader hook.
   Keeps crisp low-detail dark-asphalt + sidewalk street surfaces visible across the entire
   12km world (matching distant building-shell-lod visibility and Enviro fog), while cleanly
   discarding fragments inside the active high-detail ZRM1 realRoadMesh coverage disc so there
   is zero Z-fighting or overlap near the camera. */

const RIBBON_VERT_PARS = `#include <common>
uniform vec2 uCutCenter;
uniform float uCutRadius;
attribute float aRoadEdge;
varying vec2 vRoadWorldXZ;
varying float vRoadEdgeU;`;

const STRIPE_VERT_PARS = `#include <common>
uniform vec2 uCutCenter;
uniform float uCutRadius;
varying vec2 vRoadWorldXZ;`;

const RIBBON_BEGIN_VERT = `#include <begin_vertex>
vec4 rrWp = modelMatrix * vec4( transformed, 1.0 );
vRoadWorldXZ = rrWp.xz;
vRoadEdgeU = aRoadEdge;
float rrCamD = length( cameraPosition - rrWp.xyz );
float rrSeam = uCutRadius > 0.0 ? smoothstep( uCutRadius - 2.0, uCutRadius + 28.0, length( rrWp.xz - uCutCenter ) ) : 1.0;
transformed.y += clamp( ( rrCamD - 130.0 ) * 0.0016, 0.0, 0.65 ) * rrSeam;`;

const STRIPE_BEGIN_VERT = `#include <begin_vertex>
vec4 rrWp = modelMatrix * vec4( transformed, 1.0 );
vRoadWorldXZ = rrWp.xz;
float rrCamD = length( cameraPosition - rrWp.xyz );
float rrSeam = uCutRadius > 0.0 ? smoothstep( uCutRadius - 2.0, uCutRadius + 28.0, length( rrWp.xz - uCutCenter ) ) : 1.0;
transformed.y += clamp( ( rrCamD - 130.0 ) * 0.0016, 0.0, 0.65 ) * rrSeam;`;

const RIBBON_FRAG_PARS = `#include <common>
uniform vec2 uCutCenter;
uniform float uCutRadius;
varying vec2 vRoadWorldXZ;
varying float vRoadEdgeU;`;

const STRIPE_FRAG_PARS = `#include <common>
uniform vec2 uCutCenter;
uniform float uCutRadius;
varying vec2 vRoadWorldXZ;`;

const RIBBON_FRAG_COLOR = `#include <color_fragment>
if ( uCutRadius > 0.0 && length( vRoadWorldXZ - uCutCenter ) < uCutRadius ) discard;
float rrEdge = abs( vRoadEdgeU - 0.5 ) * 2.0;
float rrSidewalk = smoothstep( 0.74, 0.84, rrEdge );
float rrCenter = ( 1.0 - smoothstep( 0.025, 0.085, rrEdge ) ) * 0.075;
diffuseColor.rgb = mix( diffuseColor.rgb + vec3( rrCenter ), vec3( 0.34, 0.36, 0.38 ), rrSidewalk );`;

const STRIPE_FRAG_COLOR = `#include <color_fragment>
if ( uCutRadius > 0.0 && length( vRoadWorldXZ - uCutCenter ) < uCutRadius ) discard;`;

export function createRoadCutoutUniforms(THREE) {
  return {
    uCutCenter: { value: new THREE.Vector2(0, 0) },
    uCutRadius: { value: -1.0 }
  };
}

export function attachRoadRibbonCutout(mat, cutoutUniforms, isStripe = false) {
  if (!mat || !cutoutUniforms) return mat;
  mat.customProgramCacheKey = () => (isStripe ? 'zombera-road-stripe-cutout-v1' : 'zombera-road-ribbon-cutout-v1');
  mat.onBeforeCompile = shader => {
    shader.uniforms.uCutCenter = cutoutUniforms.uCutCenter;
    shader.uniforms.uCutRadius = cutoutUniforms.uCutRadius;
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', isStripe ? STRIPE_VERT_PARS : RIBBON_VERT_PARS)
      .replace('#include <begin_vertex>', isStripe ? STRIPE_BEGIN_VERT : RIBBON_BEGIN_VERT);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', isStripe ? STRIPE_FRAG_PARS : RIBBON_FRAG_PARS)
      .replace('#include <color_fragment>', isStripe ? STRIPE_FRAG_COLOR : RIBBON_FRAG_COLOR);
  };
  return mat;
}

export function resolveRoadCoverage(cx, cz, radius, fallbackTarget) {
  const x = Number.isFinite(cx) ? cx : (fallbackTarget ? fallbackTarget.x : 0);
  const z = Number.isFinite(cz) ? cz : (fallbackTarget ? fallbackTarget.z : 0);
  const r = Math.min(2200, Math.max(150, Number(radius) > 10 ? Number(radius) : 850));
  return { x, z, r };
}

export function syncRoadRibbonCutout(roadsGroup, realRoadMesh, coverage, layers) {
  if (!roadsGroup) return;
  const showRoads = Boolean(layers && layers.roads);
  const showReal = Boolean(realRoadMesh && showRoads && layers && layers.roadMesh);
  const cu = roadsGroup.userData && roadsGroup.userData.roadCutoutUniforms;
  if (!cu) {
    roadsGroup.visible = showRoads && !showReal;
    return;
  }
  roadsGroup.visible = showRoads;
  if (showReal && coverage && Number.isFinite(coverage.x) && Number.isFinite(coverage.z) && coverage.r > 0) {
    cu.uCutCenter.value.set(coverage.x, coverage.z);
    cu.uCutRadius.value = coverage.r + 5.0;
  } else {
    cu.uCutRadius.value = -1.0;
  }
}
