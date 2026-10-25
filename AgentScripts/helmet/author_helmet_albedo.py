"""Author a single-tone SWAT helmet texture set in the prepared 64-island atlas (no collage sampling).

    # preview: UV-space head-frame coordinate map + region statistics
    blender -b clothes-fit\helmet\fitted-tex-2048.blend \
        --python AgentScripts\helmet\author_helmet_albedo.py -- --preview clothes-fit\helmet\authored\coords.png

    # author the set
    blender -b clothes-fit\helmet\fitted-tex-2048.blend \
        --python AgentScripts\helmet\author_helmet_albedo.py -- \
        --out clothes-fit\helmet\authored --art "clothes-fit\helmet\rebake-2048\m512\Swat Helmet_basecolor_2048.png"

WHY. The shipping albedo is a 2048 collage of photographed helmet fragments, so its tone steps are in the
pixels and no unwrap removes them (measured: TEXTURE.md). The only fix is to stop sampling it. This script
paints the atlas from rules instead.

TWO SOURCES OF SHAPE, deliberately separated:

  * **Where things are** comes from the rig's own landmarks in the HEAD FRAME - up from `Head`, right from
    `LeftEye`/`RightEye`, forward = right x up. Measured on the fitted male: eyes at v=+0.1066 w=+0.1180,
    ears at u=+/-0.0785 v=+0.0706 w=+0.0535, helmet extent v -0.077..+0.273. That is the only frame in
    which "the visor is at eye height and the ear cups are at the sides" is true for both rigs.
  * **Exact outlines** (the goggle shape, the ear pads) come from the *existing* bake's dark regions -
    shape only. Tone is never inherited: every region is repainted from the palette below.

ALL PATTERNS ARE FUNCTIONS OF 3D POSITION, never of UV. A UV-space pattern would change scale and
orientation at every island boundary, which is the seam artefact this exercise exists to remove; a
position-driven one is seamless by construction.

Outputs (linear float, saved 8-bit): albedo, roughness, metallic, normal. The normal here is a *tangent
space* bump built from the authored height field (micro detail). The helmet's large-scale form is not
invented - it comes from the geometry-only re-bake (`bake_normal_geometry_only.py`), which is multiplied
into the same material separately.
"""

import argparse
import json
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--preview", default=None)
p.add_argument("--out", default=None)
p.add_argument("--art", default=None, help="baked basecolor of the SAME atlas, used for shape masks only")
p.add_argument("--res", type=int, default=2048)
p.add_argument("--helmet", default="Swat Helmet_M")
p.add_argument("--rig", default="Hips")
p.add_argument("--debug", action="store_true")
opts = p.parse_args(args)
RES = opts.res

# ---------------------------------------------------------------- palette (linear, not sRGB)
C_SHELL = np.array([0.030, 0.031, 0.028], dtype=np.float32)
C_MASK = np.array([0.018, 0.019, 0.018], dtype=np.float32)
C_VISOR = np.array([0.004, 0.004, 0.005], dtype=np.float32)
C_EAR = np.array([0.008, 0.008, 0.008], dtype=np.float32)
C_GROOVE = np.array([0.55], dtype=np.float32)      # multiplier on the shell colour
R_SHELL, R_MASK, R_VISOR, R_EAR = 0.62, 0.88, 0.20, 0.75


def log(m):
    print("[author] %s" % m, flush=True)


# ---------------------------------------------------------------- head frame
helmet = bpy.data.objects[opts.helmet]
rig = bpy.data.objects[opts.rig]
for pb in rig.pose.bones:
    pb.matrix_basis.identity()
bpy.context.view_layer.update()
mw = rig.matrix_world
bones = rig.data.bones
head_h = mw @ bones["Head"].head_local
up = (mw @ bones["Head"].tail_local - head_h).normalized()
right = (mw @ bones["LeftEye"].head_local - mw @ bones["RightEye"].head_local).normalized()
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
eye_v = (mw @ bones["LeftEye"].head_local - head_h).dot(up)
eye_w = (mw @ bones["LeftEye"].head_local - head_h).dot(forward)
ear_u = abs((mw @ bones["LeftEar"].head_local - head_h).dot(right))
ear_v = (mw @ bones["LeftEar"].head_local - head_h).dot(up)
ear_w = (mw @ bones["LeftEar"].head_local - head_h).dot(forward)
log("frame: eye v=%.4f w=%.4f  ear u=+/-%.4f v=%.4f w=%.4f" % (eye_v, eye_w, ear_u, ear_v, ear_w))

# ---------------------------------------------------------------- rasterise atlas -> world pos + normal
deps = bpy.context.evaluated_depsgraph_get()
ev = helmet.evaluated_get(deps)
me = ev.to_mesh()
me.calc_loop_triangles()
obj_mw = helmet.matrix_world
co = np.array([tuple(obj_mw @ v.co) for v in me.vertices], dtype=np.float64)
nr = np.array([tuple(obj_mw.to_3x3() @ v.normal) for v in me.vertices], dtype=np.float64)
uv_layer = me.uv_layers.active
uv = np.array([tuple(d.uv) for d in uv_layer.data], dtype=np.float64)
tris = [(tuple(t.vertices), tuple(t.loops)) for t in me.loop_triangles]
area3d = 0.0
for verts, _ in tris:
    a, b, c = co[list(verts)]
    area3d += 0.5 * float(np.linalg.norm(np.cross(b - a, c - a)))
log("mesh %d verts, %d tris, surface area %.5f m2" % (len(me.vertices), len(tris), area3d))

texels = RES * RES
pos = np.zeros((texels, 3), dtype=np.float32)
nrm = np.zeros((texels, 3), dtype=np.float32)
covered = np.zeros(texels, dtype=bool)

for verts, loops in tris:
    p0, p1, p2 = co[list(verts)]
    t0, t1, t2 = uv[list(loops)] * RES      # texel space, matching the gx/gy grid below
    n0, n1, n2 = nr[list(verts)]
    xs = np.array([t0[0], t1[0], t2[0]])
    ys = np.array([t0[1], t1[1], t2[1]])
    x0, x1 = max(0, int(np.floor(xs.min()))), min(RES, int(np.ceil(xs.max())))
    y0, y1 = max(0, int(np.floor(ys.min()))), min(RES, int(np.ceil(ys.max())))
    if x1 <= x0 or y1 <= y0:
        continue
    d = (t1[0] - t0[0]) * (t2[1] - t0[1]) - (t2[0] - t0[0]) * (t1[1] - t0[1])
    if abs(d) < 1e-12:
        continue
    gx, gy = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
    a = ((gx - t0[0]) * (t2[1] - t0[1]) - (t2[0] - t0[0]) * (gy - t0[1])) / d
    b = ((t1[0] - t0[0]) * (gy - t0[1]) - (gx - t0[0]) * (t1[1] - t0[1])) / d
    c = 1.0 - a - b
    inside = (a >= -1e-9) & (b >= -1e-9) & (c >= -1e-9)
    if not inside.any():
        continue
    idx = (((gy[inside] - 0.5).astype(np.int64)) * RES + (gx[inside] - 0.5).astype(np.int64))
    w = np.stack([c[inside], a[inside], b[inside]], axis=1)
    pos[idx] = (w[:, 0:1] * p0 + w[:, 1:2] * p1 + w[:, 2:3] * p2).astype(np.float32)
    nv = w[:, 0:1] * n0 + w[:, 1:2] * n1 + w[:, 2:3] * n2
    nv /= np.maximum(np.linalg.norm(nv, axis=1, keepdims=True), 1e-9)
    nrm[idx] = nv.astype(np.float32)
    covered[idx] = True

ev.to_mesh_clear()
uv_area = float(np.sum([abs((uv[list(l)][1][0] - uv[list(l)][0][0]) * (uv[list(l)][2][1] - uv[list(l)][0][1])
                           - (uv[list(l)][2][0] - uv[list(l)][0][0]) * (uv[list(l)][1][1] - uv[list(l)][0][1]))
                        * 0.5 for _, l in tris]))
texels_per_m = float(np.sqrt((RES * RES * uv_area) / max(area3d, 1e-9)))
log("coverage %.1f%%  uv area %.4f  texels/m %.0f" % (100.0 * covered.sum() / texels, uv_area, texels_per_m))

rel = pos - np.array(tuple(head_h), dtype=np.float32)
U = rel @ np.array(tuple(right), dtype=np.float32)
V = rel @ np.array(tuple(up), dtype=np.float32)
W = rel @ np.array(tuple(forward), dtype=np.float32)

if opts.preview:
    os.makedirs(os.path.dirname(os.path.abspath(opts.preview)), exist_ok=True)
    lo = np.array([U[covered].min(), V[covered].min(), W[covered].min()])
    hi = np.array([U[covered].max(), V[covered].max(), W[covered].max()])
    span = np.maximum(hi - lo, 1e-9)
    rgba = np.zeros((texels, 4), dtype=np.float32)
    rgba[:, 3] = 1.0
    for chan, arr in enumerate((U, V, W)):
        rgba[covered, chan] = np.clip(2.0 * (arr[covered] - lo[chan]) / span[chan] - 1.0, -1, 1) * 0.5 + 0.5
    img = bpy.data.images.new("coords", width=RES, height=RES, alpha=True)
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = os.path.abspath(opts.preview)
    img.file_format = "PNG"
    img.save()
    log("HEADFRAME u %.3f..%.3f  v %.3f..%.3f  w %.3f..%.3f"
        % (lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    log("WROTE %s" % opts.preview)
    raise SystemExit(0)

# ---------------------------------------------------------------- helpers
def box(a, r):
    """Box blur through summed-area tables (no scipy in Blender's python)."""
    if r <= 0:
        return a
    pad = np.pad(a, r + 1, mode="edge")
    c = np.pad(pad.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
    k = 2 * r + 1
    h, w = a.shape[:2]
    out = (c[k:k + h, k:k + w] - c[0:h, k:k + w] - c[k:k + h, 0:w] + c[0:h, 0:w]) / float(k * k)
    return out[..., None] if a.ndim == 3 else out


def noise(seed, radius):
    """Band-limited noise at `radius` texels, zero mean and unit spread, FLAT (one value per atlas texel).

    Returning it 2D made `mod[:, None]` broadcast to (2048, 1, 2048) against an (N, 3) albedo buffer -
    "operands could not be broadcast together with shapes (4194304,3) (2048,1,2048)".
    """
    rng = np.random.default_rng(seed)
    n = box(rng.random((RES, RES), dtype=np.float32), radius)
    n -= n.mean()
    s = n.std()
    return (n / (s if s > 1e-9 else 1.0)).ravel()


def dilate_mask(mask, rings):
    """Grow a flat mask by `rings` 4-connected steps, without wrapping across atlas rows."""
    cur = mask.copy()
    idx = np.arange(mask.size)
    cols = idx % RES
    nb = (np.where(idx >= RES, idx - RES, -1), np.where(idx < mask.size - RES, idx + RES, -1),
          np.where(cols > 0, idx - 1, -1), np.where(cols < RES - 1, idx + 1, -1))
    for _ in range(rings):
        grown = cur.copy()
        for n in nb:
            valid = n >= 0
            src = np.zeros_like(cur)
            src[valid] = cur[n[valid]]
            grown |= src
        cur = grown
    return cur


def pad_nearest(buf, mask, reach):
    """Grow the painted region outward, nearest colour, for up to `reach` rings (flat arrays).

    Flat, not 2D: the atlas buffers are (texels, channels) and the mask is (texels,), so the 2D
    `np.roll` version raised "not enough values to unpack (expected 2, got 1)" on `h, w = mask.shape`.
    Neighbour indices are precomputed once, with -1 marking the atlas border so a row cannot wrap.

    Exact fill matters for the first rings because mip 0-2 filters sample there; beyond that the
    background is only averaged at very coarse mips, so the remainder takes the covered median instead of
    running 300 passes (this atlas's measured empty-reach is 301 px).
    """
    out = buf.copy()
    filled = mask.copy()
    idx = np.arange(mask.size)
    cols = idx % RES
    up = np.where(idx >= RES, idx - RES, -1)
    down = np.where(idx < mask.size - RES, idx + RES, -1)
    left = np.where(cols > 0, idx - 1, -1)
    right = np.where(cols < RES - 1, idx + 1, -1)
    for _ in range(reach):
        grew = False
        for nb in (up, down, left, right):
            valid = nb >= 0
            src_filled = np.zeros_like(filled)
            src_filled[valid] = filled[nb[valid]]
            take = (~filled) & src_filled
            if take.any():
                out[take] = out[nb[take]]
                filled |= take
                grew = True
        if not grew or filled.all():
            break
    if not filled.all():
        med = np.median(buf[mask], axis=0)
        out[~filled] = med
        log("padded exactly %d rings, remainder (%d texels) filled with the covered median"
            % (reach, int((~filled).sum())))
    else:
        log("padded exactly, atlas fully covered within %d rings" % reach)
    return out


def save(name, arr, channels, colorspace):
    img = bpy.data.images.new(name, width=RES, height=RES, alpha=(channels == 4), float_buffer=True)
    img.colorspace_settings.name = colorspace
    if channels == 3:
        rgba = np.ones((RES * RES, 4), dtype=np.float32)
        rgba[:, :3] = np.clip(arr, 0.0, 1.0)
    else:
        rgba = np.clip(arr, 0.0, 1.0)
    img.pixels.foreach_set(rgba.ravel())
    path = os.path.join(OUT, "%s.png" % name)
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    size = tuple(img.size)      # read BEFORE removing: the datablock is gone afterwards
    bpy.data.images.remove(img)
    log("SAVED %-34s %s" % (os.path.basename(path), size))
    return path


OUT = os.path.abspath(opts.out)
os.makedirs(OUT, exist_ok=True)

# ---------------------------------------------------------------- shape masks
# Defaults: everything is shell.
mask_visor = np.zeros(texels, dtype=bool)
mask_ear = np.zeros(texels, dtype=bool)
mask_mask = np.zeros(texels, dtype=bool)

if opts.art:
    art_img = bpy.data.images.load(os.path.abspath(opts.art))
    buf = np.empty(RES * RES * 4, dtype=np.float32)
    art_img.pixels.foreach_get(buf)
    art = buf.reshape(RES, RES, 4)[..., :3]
    bpy.data.images.remove(art_img)
    art_lum = (art @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)).ravel()
    in_eye_window = covered & (W > 0.075) & (V > 0.030) & (V < 0.180)
    if in_eye_window.any():
        thr = float(np.percentile(art_lum[in_eye_window], 25))
        log("ART reference: eye-window luma p10=%.4f p50=%.4f p90=%.4f, p25=%.4f (not used for the "
            "outline - see below)"
            % (np.percentile(art_lum[in_eye_window], 10), np.percentile(art_lum[in_eye_window], 50),
               np.percentile(art_lum[in_eye_window], 90), thr))

# GOGGLE OUTLINE: a rounded rectangle in the head frame, centred on eye height and wide enough to reach the
# temples. Deliberately GEOMETRIC. The first version took the art's dark region as the outline, which followed
# the collage's ragged edges: measured on the female render, that read as dark stains spreading above the visor
# and along the mask, and a majority filter could not fix it because the raggedness is large-scale.
u_rel = U / 0.088
v_rel = (V - eye_v) / 0.040
goggle = (np.abs(u_rel) ** 4 + np.abs(v_rel) ** 4) <= 1.0
mask_visor = covered & goggle & (W > 0.055)
near_ear = np.hypot(np.hypot(U - ear_u, V - ear_v), W - ear_w) < 0.050
mask_ear = covered & near_ear & ~mask_visor

mask_mask = covered & (W > 0.030) & (V < 0.045) & ~mask_visor & ~mask_ear


def smooth_mask(m, radius=3):
    """Majority filter: blur the mask and keep texels still above 0.5.

    A threshold on a blurred luma leaves isolated texels flickering between "visor" and "shell" along every
    boundary, which renders as speckle. A majority filter removes them while moving the boundary by less
    than the blur radius.
    """
    return box(m.reshape(RES, RES).astype(np.float32), radius).ravel() > 0.5


mask_visor = smooth_mask(mask_visor) & covered
mask_ear = smooth_mask(mask_ear) & covered & ~mask_visor
mask_mask = smooth_mask(mask_mask) & covered & ~mask_visor & ~mask_ear
mask_shell = covered & ~mask_visor & ~mask_ear & ~mask_mask
for label, m in (("shell", mask_shell), ("mask", mask_mask), ("visor", mask_visor), ("ear", mask_ear)):
    log("REGION %-6s %5.1f%% of the surface" % (label, 100.0 * m.sum() / max(1, covered.sum())))

# ---------------------------------------------------------------- albedo
albedo = np.zeros((texels, 3), dtype=np.float32)
albedo[mask_shell] = C_SHELL
albedo[mask_mask] = C_MASK
albedo[mask_visor] = C_VISOR
albedo[mask_ear] = C_EAR

# Position-driven modulation: LOW amplitude on purpose. The complaint is low-frequency tone steps, so the
# only variation allowed is fine and weak (<=6%) - enough to stop the shell reading as flat plastic.
fine = noise(11, 3)
coarse = noise(23, 26)
mod = (1.0 + 0.035 * fine + 0.030 * coarse).astype(np.float32)
albedo *= mod[:, None]

# Panel grooves: analytic in the head frame, so they are continuous across every UV island.
groove = np.zeros(texels, dtype=np.float32)
seam_ring = np.abs(V - 0.185) < 0.0022
seam_centre = (np.abs(U) < 0.0016) & (W < 0.045)
groove[np.where(seam_ring | seam_centre)[0]] = 1.0
groove[~mask_shell] = 0.0
albedo[mask_shell] *= (1.0 - 0.30 * groove[mask_shell])[:, None]
log("GROOVE %.1f%% of the surface" % (100.0 * (groove > 0).sum() / max(1, covered.sum())))

# GAP FILL BY REGION, BEFORE the global padding. UV islands leave 1-2 texel gaps, and a gap on the visor's top
# edge is nearer to the BRIM than to the visor, so the global padding filled it with shell tone - measured, that
# drew a light scratch across the visor in the albedo pass. Fill the first few rings of empty texels from the
# SAME region instead, in priority order, and let `pad_nearest` handle only what is left.
_taken = covered.copy()
for _mask, _col in ((mask_visor, C_VISOR), (mask_ear, C_EAR), (mask_mask, C_MASK), (mask_shell, C_SHELL)):
    _take = dilate_mask(_mask, 3) & ~_taken
    albedo[_take] = _col * mod[_take][:, None]
    _taken |= _take
log("gap-filled %d texels with their own region's colour" % int((_taken & ~covered).sum()))

# ---------------------------------------------------------------- roughness / metallic
rough = np.full(texels, R_SHELL, dtype=np.float32)
rough[mask_mask] = R_MASK
rough[mask_visor] = R_VISOR
rough[mask_ear] = R_EAR
rough *= (1.0 + 0.06 * fine).astype(np.float32)
rough = np.clip(rough, 0.03, 0.98)
metal = np.zeros(texels, dtype=np.float32)

# ---------------------------------------------------------------- height -> tangent-space normal
height = np.zeros(texels, dtype=np.float32)
# orange peel on the shell, a coarser weave on the fabric mask, almost nothing on the visor
height[mask_shell] = 0.00008 * fine[mask_shell]
weave = (np.cos(pos @ np.array([3141.6, 0.0, 0.0], dtype=np.float32))
         * np.cos(pos @ np.array([0.0, 0.0, 3141.6], dtype=np.float32)))
height[mask_mask] = 0.00022 * (0.5 * fine[mask_mask] + 0.5 * weave[mask_mask])
height[mask_visor] = 0.00002 * fine[mask_visor]
height -= 0.0006 * groove                      # grooves are recessed

# SMOOTH ACROSS REGION BORDERS. Each region has its own micro-detail amplitude, so the raw height field
# STEPS at every region boundary, and a step becomes a steep normal slope. Measured: that drew a dark rim
# around the visor and the fabric mask on the female render - bright/dark banding that was absent from the
# albedo pass, which is how it was identified as shading rather than paint. A 2-px blur spreads the step
# over ~5 texels, taking a 0.3 mm step from ~35 deg of extra tilt to ~6 deg.
height = box(height.reshape(RES, RES), 2).ravel().reshape(RES, RES)
height = pad_nearest(height.reshape(RES * RES, 1), covered, 64)[:, 0].reshape(RES, RES)   # 2D for np.gradient
gy, gx = np.gradient(height)
nx = -gx * texels_per_m
ny = -gy * texels_per_m
nz = np.ones_like(nx)
ln = np.sqrt(nx * nx + ny * ny + nz * nz)
# axis=-1 then reshape: stacking on axis=1 gave (RES, 3, RES), which blew up the normalisation with
# "operands could not be broadcast together with shapes (4194304,3) (2048,1,2048)".
normal = (np.stack([nx / ln, ny / ln, nz / ln], axis=-1)).reshape(texels, 3) * 0.5 + 0.5
log("SLOPE nx p95=%.3f ny p95=%.3f  (dh/dtexel x p95=%.3e)" % (np.percentile(np.abs(nx), 95), np.percentile(np.abs(ny), 95), np.percentile(np.abs(gx), 95)))
log("height p05=%.6f p50=%.6f p95=%.6f m; normal tilt p95=%.1f deg"
    % (np.percentile(height, 5), np.percentile(height, 50), np.percentile(height, 95),
       np.degrees(np.arccos(np.clip(np.percentile(normal[:, 2] * 2 - 1, 95), -1, 1)))))

# ---------------------------------------------------------------- pad every map, then save
albedo = pad_nearest(albedo, covered, 64)
rough = pad_nearest(rough[:, None], covered, 64)[:, 0]
metal = pad_nearest(metal[:, None], covered, 64)[:, 0]
normal = pad_nearest(normal, covered, 64)
normal /= np.maximum(np.linalg.norm(normal * 2 - 1, axis=1, keepdims=True), 1e-9)
normal = (normal * 2 - 1) * 0.5 + 0.5

paths = {
    "albedo": save("Swat Helmet_albedo_authored_2048", albedo, 3, "sRGB"),
    "roughness": save("Swat Helmet_roughness_authored_2048", np.repeat(rough[:, None], 3, axis=1), 3, "Non-Color"),
    "metallic": save("Swat Helmet_metallic_authored_2048", np.repeat(metal[:, None], 3, axis=1), 3, "Non-Color"),
    "normal": save("Swat Helmet_normal_bump_2048", normal, 3, "Non-Color"),
}

# Region mask, for MEASUREMENT rather than rendering: R=shell, G=mask, B=visor, A=ear. Without it there is no
# way to ask "how uniform is the shell", because the albedo pass also contains the deliberately black visor and
# the darker fabric, and that design contrast dominates any whole-helmet statistic.
region = np.zeros((texels, 4), dtype=np.float32)
region[mask_shell, 0] = 1.0
region[mask_mask, 1] = 1.0
region[mask_visor, 2] = 1.0
region[mask_ear, 3] = 1.0
paths["regions"] = save("Swat Helmet_regions_2048", region, 4, "Non-Color")

with open(os.path.join(OUT, "author_report.txt"), "w", encoding="utf-8") as fh:
    for label, m in (("shell", mask_shell), ("mask", mask_mask), ("visor", mask_visor), ("ear", mask_ear)):
        fh.write("%s %.4f\n" % (label, float(m.sum()) / max(1, covered.sum())))
    # albedo has been PADDED by now, so it covers every texel; index it with the full-size masks, not with
    # `covered` (that mismatch raised "boolean index did not match indexed array ... 2428579 but 4194304").
    lum_full = albedo @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
    lum = lum_full[covered]
    fh.write("albedo_lum p05 %.4f p50 %.4f p95 %.4f\n"
             % (np.percentile(lum, 5), np.percentile(lum, 50), np.percentile(lum, 95)))
    # Low-frequency tone spread of the SHELL ONLY - the number the "single tone" claim is actually about.
    # The INTERIOR (shell texels more than 64 px from any other region) is reported separately, because a
    # whole-shell statistic is dominated by texels next to the deliberately black visor.
    shell_img = np.zeros((RES, RES), dtype=np.float32)
    shell_img.ravel()[mask_shell] = lum_full[mask_shell]
    fh.write("shell_lowfreq_std_r64 %.5f\n" % float(np.std(box(shell_img, 64).ravel()[mask_shell])))
    fh.write("shell_lowfreq_std_r16 %.5f\n" % float(np.std(box(shell_img, 16).ravel()[mask_shell])))
    shell2d = mask_shell.reshape(RES, RES)
    interior = box(shell2d.astype(np.float32), 64).ravel() > 0.999
    if interior.any():
        fh.write("shell_interior_fraction %.4f\n" % (float(interior.sum()) / mask_shell.sum()))
        fh.write("shell_interior_lowfreq_std_r64 %.5f\n"
                 % float(np.std(box(shell_img, 64).ravel()[interior])))
        fh.write("shell_interior_lowfreq_std_r16 %.5f\n"
                 % float(np.std(box(shell_img, 16).ravel()[interior])))
        fh.write("shell_interior_lum_p50 %.5f\n" % float(np.median(lum_full[interior])))
log("REPORT author_report.txt written (shell uniformity included)")

report = {
    "res": RES,
    "coverage": round(float(covered.sum()) / texels, 4),
    "texels_per_m": round(texels_per_m, 1),
    "regions": {k: round(float(m.sum()) / max(1, covered.sum()), 4)
                for k, m in (("shell", mask_shell), ("mask", mask_mask),
                             ("visor", mask_visor), ("ear", mask_ear))},
    "albedo_median_linear": [round(float(np.median(albedo[covered][:, c])), 5) for c in range(3)],
    "paths": paths,
}
with open(os.path.join(OUT, "author.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)
log("REPORT %s" % json.dumps(report))
log("DONE_AUTHOR")
