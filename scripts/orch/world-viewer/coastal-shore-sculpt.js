/* coastal-shore-sculpt.js - Organic coastline contour sculpting & water alpha builder
   for Zombera's 3D World Viewer. Spreads tight rectangular inlet corners over a wide
   natural sweeping cove radius and adds deterministic multi-frequency world-space
   headland/cove undulation strictly inside the low coastal shelf (locking inland
   terrain, roads, lots, and buildings above seaLevel + 2.4m untouched). */

function smoothstep(e0, e1, x) {
  const t = Math.max(0, Math.min(1, (x - e0) / (e1 - e0)));
  return t * t * (3 - 2 * t);
}

function sampleBilinear(arr, W, H, fx, fz) {
  const cx = Math.max(0, Math.min(W - 1.001, fx));
  const cz = Math.max(0, Math.min(H - 1.001, fz));
  const ix = Math.floor(cx), iz = Math.floor(cz);
  const tx = cx - ix, tz = cz - iz;
  const r0 = iz * W + ix, r1 = r0 + W;
  return (arr[r0] * (1 - tx) + arr[r0 + 1] * tx) * (1 - tz) + (arr[r1] * (1 - tx) + arr[r1 + 1] * tx) * tz;
}

function coastalWarpMeters(wx, wz) {
  const dx =
    Math.sin(wx * 0.025 + wz * 0.018 + 1.3) * 46.0 +
    Math.cos(wx * 0.014 - wz * 0.028 - 0.8) * 34.0 +
    Math.sin(wx * 0.053 - wz * 0.039 + 2.1) * 18.0 +
    Math.cos(wx * 0.104 + wz * 0.089 - 0.5) * 8.0;
  const dz =
    Math.cos(wx * 0.022 - wz * 0.026 + 2.0) * 56.0 +
    Math.sin(wx * 0.031 + wz * 0.015 - 0.4) * 38.0 +
    Math.cos(wx * 0.047 + wz * 0.058 + 1.1) * 20.0 +
    Math.sin(-wx * 0.092 + wz * 0.109 + 2.4) * 8.5;
  return [dx, dz];
}

function dilateShoreBelt(seed, W, H, radius) {
  const n = W * H, tmp = new Uint8Array(n), belt = new Uint8Array(n);
  for (let j = 0; j < H; j++) {
    const r = j * W; let cnt = 0;
    for (let i = 0; i < Math.min(radius + 1, W); i++) cnt += seed[r + i];
    for (let i = 0; i < W; i++) {
      if (cnt > 0) tmp[r + i] = 1;
      if (i - radius >= 0) cnt -= seed[r + i - radius];
      if (i + radius + 1 < W) cnt += seed[r + i + radius + 1];
    }
  }
  for (let i = 0; i < W; i++) {
    let cnt = 0;
    for (let j = 0; j < Math.min(radius + 1, H); j++) cnt += tmp[j * W + i];
    for (let j = 0; j < H; j++) {
      if (cnt > 0) belt[j * W + i] = 1;
      if (j - radius >= 0) cnt -= tmp[(j - radius) * W + i];
      if (j + radius + 1 < H) cnt += tmp[(j + radius + 1) * W + i];
    }
  }
  return belt;
}

function boxBlurSeparable(a, b, W, H, br, passes) {
  const inv = 1 / (2 * br + 1);
  for (let p = 0; p < passes; p++) {
    for (let j = 0; j < H; j++) {
      const r = j * W;
      let s = a[r] * (br + 1);
      for (let i = 1; i <= br && i < W; i++) s += a[r + i];
      if (br >= W) s += a[r + W - 1] * (br - W + 1);
      for (let i = 0; i < W; i++) {
        b[r + i] = s * inv;
        const outI = i - br < 0 ? 0 : i - br;
        const inI = i + br + 1 >= W ? W - 1 : i + br + 1;
        s += a[r + inI] - a[r + outI];
      }
    }
    for (let i = 0; i < W; i++) {
      let s = b[i] * (br + 1);
      for (let j = 1; j <= br && j < H; j++) s += b[j * W + i];
      if (br >= H) s += b[(H - 1) * W + i] * (br - H + 1);
      for (let j = 0; j < H; j++) {
        a[j * W + i] = s * inv;
        const outJ = j - br < 0 ? 0 : j - br;
        const inJ = j + br + 1 >= H ? H - 1 : j + br + 1;
        s += b[inJ * W + i] - b[outJ * W + i];
      }
    }
  }
}

export function smoothCoastalHeights(heights, W, H, seaLevel = 0, waterMask = null, passes = 3, ox = 0, oz = 0, cell = 15) {
  const n = W * H;
  const out = new Float32Array(heights || 0);
  if (W < 5 || H < 5 || out.length < n) return out;
  void waterMask;

  const isLand = new Uint8Array(n), seed = new Uint8Array(n);
  for (let k = 0; k < n; k++) isLand[k] = heights[k] > seaLevel + 0.15 ? 1 : 0;
  let hasCoast = false;
  for (let j = 1; j < H - 1; j++) {
    const r = j * W;
    for (let i = 1; i < W - 1; i++) {
      const k = r + i, l0 = isLand[k];
      if (isLand[k - 1] !== l0 || isLand[k + 1] !== l0 || isLand[k - W] !== l0 || isLand[k + W] !== l0) {
        seed[k] = 1; hasCoast = true;
      }
    }
  }
  if (!hasCoast) return out;

  const effCell = Math.max(cell || 15, 2);
  const belt = dilateShoreBelt(seed, W, H, Math.max(5, Math.min(14, Math.round(180 / effCell))));

  // Symmetric [-1, +1] level-set field blurred widely (~105m sweep) rounds square inlet corners
  // into sweeping natural coves without deep water eroding coastal banks.
  const phiA = new Float32Array(n), phiB = new Float32Array(n);
  for (let k = 0; k < n; k++) phiA[k] = Math.max(-1, Math.min(1, (heights[k] - seaLevel) / 3.0));
  const br = Math.max(2, Math.min(6, Math.round(62 / effCell)));
  boxBlurSeparable(phiA, phiB, W, H, br, 3);

  const invCell = 1 / effCell, active = [];
  for (let j = 1; j < H - 1; j++) {
    const r = j * W;
    for (let i = 1; i < W - 1; i++) {
      const k = r + i;
      if (!belt[k]) continue;
      const origDh = heights[k] - seaLevel;
      if (origDh >= 2.4) continue;
      active.push(k);
      const wx = ox + (i + 0.5) * effCell, wz = oz + (j + 0.5) * effCell;
      const [dx, dz] = coastalWarpMeters(wx, wz);
      const warpedPhi = sampleBilinear(phiA, W, H, i + dx * invCell, j + dz * invCell);
      const newPhi = phiA[k] * 0.34 + warpedPhi * 0.66;
      const targetDh = newPhi >= 0 ? newPhi * 2.85 : newPhi * 5.2;

      if (targetDh > origDh) {
        const guard = smoothstep(2.4, 0.2, origDh);
        const liftDh = Math.min(2.65, Math.max(origDh, targetDh));
        out[k] = seaLevel + origDh + (liftDh - origDh) * guard;
      } else {
        const coveGuard = smoothstep(1.0, -0.3, origDh);
        out[k] = seaLevel + origDh + (targetDh - origDh) * 0.72 * coveGuard;
      }
    }
  }

  const nxt = new Float32Array(out);
  const fairPasses = Math.max(passes || 3, 3);
  for (let p = 0; p < fairPasses; p++) {
    nxt.set(out);
    for (let a = 0; a < active.length; a++) {
      const k = active[a];
      const w = smoothstep(2.4, 0.4, heights[k] - seaLevel) * 0.75;
      if (w <= 0.005) continue;
      const avg = (out[k - W - 1] + 2 * out[k - W] + out[k - W + 1] + 2 * out[k - 1] + 4 * out[k] + 2 * out[k + 1] + out[k + W - 1] + 2 * out[k + W] + out[k + W + 1]) * 0.0625;
      nxt[k] = out[k] + w * (avg - out[k]);
    }
    out.set(nxt);
  }
  return out;
}

export function buildWaterAlphaTex(THREE, meshY, W, H, seaLevel) {
  if (!THREE || typeof THREE.DataTexture !== 'function' || W < 2 || H < 2) return null;
  const n = W * H, a = new Float32Array(n), b = new Float32Array(n);
  for (let k = 0; k < n; k++) {
    const t = Math.min(1, Math.max(0, ((seaLevel + 0.08) - meshY[k] + 0.08) / 2.25));
    a[k] = t * t * (3 - 2 * t);
  }
  for (let p = 0; p < 2; p++) {
    b.set(a);
    for (let j = 1; j < H - 1; j++) {
      for (let i = 1; i < W - 1; i++) {
        const k = j * W + i;
        if ((a[k] <= 0 && a[k - 1] <= 0 && a[k + 1] <= 0 && a[k - W] <= 0 && a[k + W] <= 0) ||
            (a[k] >= 1 && a[k - 1] >= 1 && a[k + 1] >= 1 && a[k - W] >= 1 && a[k + W] >= 1)) continue;
        b[k] = (a[k - W - 1] + 2 * a[k - W] + a[k - W + 1] + 2 * a[k - 1] + 4 * a[k] + 2 * a[k + 1] + a[k + W - 1] + 2 * a[k + W] + a[k + W + 1]) * 0.0625;
      }
    }
    a.set(b);
  }
  const rgba = new Uint8Array(n * 4);
  for (let j = 0; j < H; j++) {
    const dstRow = (H - 1 - j) * W, srcRow = j * W;
    for (let i = 0; i < W; i++) {
      const v = Math.round(Math.min(1, Math.max(0, a[srcRow + i])) * 255), o = (dstRow + i) * 4;
      rgba[o] = rgba[o + 1] = rgba[o + 2] = v; rgba[o + 3] = 255;
    }
  }
  const tex = new THREE.DataTexture(rgba, W, H, THREE.RGBAFormat);
  tex.magFilter = tex.minFilter = THREE.LinearFilter;
  tex.wrapS = tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.generateMipmaps = false; tex.needsUpdate = true;
  return tex;
}
