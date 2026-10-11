"""Drain/gutter and tactile (detectable warning) paving texture sets.

Both are sized FROM THEIR REAL PRODUCT GEOMETRY rather than from a round number
of pixels, because both are surfaces whose whole function is a specific
dimension - and a tactile surface at the wrong pitch is a legally wrong surface,
not merely an odd-looking one.

TACTILE, warning type (truncated domes):
    dome base diameter   25 mm
    dome pitch           62.5 mm   (a 40 x 40 array of domes per 2.5 m module)
    dome height           5 mm     truncated, NOT hemispherical
A dome that is as tall as it is wide is the single most common way procedural
tactile paving reads wrong: real truncated domes are visibly flat-topped. The
cap is therefore a scaled sphere (see paver_lib.dome_height), and the flat top is
what catches the specular highlight that makes the surface legible.

DRAIN, channel-and-grate:
    tile                 1.00 m across x 2.00 m along
    grate bay            0.50 m along, centred, repeating every 2.00 m
    grate width          0.30 m, centred across the band
    grate recess        18 mm below grade
    channel fall        6 mm across the tile, toward the grate
The 2.00 m along-length is chosen to MATCH the sidewalk slab tile, so a combined
pavement-drain-detail material tiles at one shared scale instead of needing two
different repeats on one mesh.
"""

import math
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import paver_lib as pl  # noqa: E402

# ---- tactile -------------------------------------------------------------

TACTILE_TILE_M = 2.0
TACTILE_DOME_PITCH_M = 0.0625
TACTILE_DOME_DIAM_M = 0.025
TACTILE_DOME_HEIGHT_M = 0.005
TACTILE_SEED = 20261004

TACTILE_CONCRETE_RGB = (0.545, 0.535, 0.520)   # slightly warmer than the slab
TACTILE_ROUGH = 0.70

# ---- drain ---------------------------------------------------------------

DRAIN_TILE_X_M = 1.0
DRAIN_TILE_Y_M = 2.0
DRAIN_BAY_LEN_M = 0.50
DRAIN_WIDTH_M = 0.30
DRAIN_RECESS_M = 0.018
DRAIN_CHANNEL_FALL_M = 0.006
DRAIN_SEED = 20261005

GRATE_RGB = (0.115, 0.115, 0.118)
GRATE_RUST_RGB = (0.240, 0.135, 0.070)
DRAIN_CONCRETE_RGB = (0.566, 0.560, 0.552)
DRAIN_ROUGH_GRATE = 0.55
DRAIN_ROUGH_CONCRETE = 0.74


def build(out_dir, size=2048):
    os.makedirs(out_dir, exist_ok=True)
    _build_tactile(out_dir, size)
    _build_drain(out_dir, size)
    print("DRAINS_DONE")


# ---------------------------------------------------------------------------
# Tactile paving
# ---------------------------------------------------------------------------

def _build_tactile(out_dir, size):
    mpt = TACTILE_TILE_M / size
    aa = mpt * 1.2
    cell = TACTILE_DOME_PITCH_M
    radius = TACTILE_DOME_DIAM_M * 0.5

    height = [0.0] * (size * size)
    dome_field = [0.0] * (size * size)

    base_h = TACTILE_DOME_HEIGHT_M + 0.002

    for j in range(size):
        v = (j + 0.5) / size
        y_m = (j + 0.5) * mpt
        for i in range(size):
            u = (i + 0.5) / size
            x_m = (i + 0.5) * mpt
            p = j * size + i

            # Distance to the nearest dome centre on a periodic grid. Computed
            # from a wrapped offset rather than by iterating neighbouring cells,
            # so the cost is constant and the 40x40 array cannot make this
            # quadratic.
            cx = ((x_m + cell * 0.5) % cell) - cell * 0.5
            cy = ((y_m + cell * 0.5) % cell) - cell * 0.5
            d = math.sqrt(cx * cx + cy * cy)

            cap = pl.dome_height(cx, cy, radius)
            # Soft membership so the dome edge does not stair-step, plus the
            # scaling that turns a hemisphere into a truncated dome.
            inside = pl.band_mask(d, radius, aa)

            hgt = pl.dome_height(cx, cy, radius * 0.98) if inside > 0.0 else 0.0
            dome = cap * inside
            dome_field[p] = dome

            # Substrate undulation and a slight bedding-sand irregularity, so
            # the field between domes is not a perfectly flat plate.
            undul = pl.fbm(u, v, 3, 3, TACTILE_SEED + 1) - 0.5
            h = base_h + dome * TACTILE_DOME_HEIGHT_M + undul * 0.0012
            height[p] = hgt * 0.0 + h

    normal_bytes = pl.normals_from_height(height, size, size, mpt, 1.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Tactile_Normal.png"),
                 size, size, normal_bytes, 2)

    height_span = pl.write_height_png(
        os.path.join(out_dir, "T_Pavement_Tactile_Height.png"), height, size, size)

    ao = pl.ao_from_height(height, size, size, mpt, 0.02, 6.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Tactile_AO.png"),
                 size, size, _ao_rgba(ao), 6)

    albedo = pl.Canvas(size, size, TACTILE_TILE_M, TACTILE_TILE_M)
    rough = pl.Canvas(size, size, TACTILE_TILE_M, TACTILE_TILE_M)
    for j in range(size):
        v = (j + 0.5) / size
        for i in range(size):
            u = (i + 0.5) / size
            p = j * size + i
            dome = dome_field[p]

            base = pl.mix_rgb(TACTILE_CONCRETE_RGB, (0.34, 0.335, 0.325),
                              max(0.0, pl.fbm(u, v, 20, 3, TACTILE_SEED + 2) - 0.6) * 1.8)
            # Dome tops polish where they are walked on, so they read lighter
            # AND smoother than the field. Both, or it looks like painted dots.
            rgb = pl.mix_rgb(base, (0.63, 0.625, 0.615), dome * 0.55)
            albedo.set(i, j, rgb)

            r = pl.mix(TACTILE_ROUGH, TACTILE_ROUGH - 0.14, dome)
            rough.set(i, j, (0.0, r, 0.0))

    pl.write_png(os.path.join(out_dir, "T_Pavement_Tactile_Albedo.png"),
                 size, size, albedo.data, 2)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Tactile_Roughness.png"),
                 size, size, rough.data, 2)

    gloss = bytearray(size * size * 4)
    for p in range(size * size):
        o = p * 4
        gloss[o + 0] = 0
        gloss[o + 1] = 0
        gloss[o + 2] = 0
        gloss[o + 3] = 255 - rough.data[p * 3 + 1]
    pl.write_png(os.path.join(out_dir, "T_Pavement_Tactile_MetallicGloss.png"),
                 size, size, gloss, 6)

    print("TACTILE_SIZE=%d" % size)
    print("TACTILE_TILE_M=%.3f" % TACTILE_TILE_M)
    print("TACTILE_PITCH_MM=%.1f" % (TACTILE_DOME_PITCH_M * 1000.0))
    print("TACTILE_DOMES_PER_TILE=%d" % int(TACTILE_TILE_M / TACTILE_DOME_PITCH_M))
    print("TACTILE_HEIGHT_RANGE_M=%.4f" % height_span)


# ---------------------------------------------------------------------------
# Drain / gutter
# ---------------------------------------------------------------------------

def _build_drain(out_dir, size):
    """Non-square: 1 m across, 2 m along, at the same px/m as the slab set."""
    w = size // 2               # 1 m across
    h = size                    # 2 m along
    mpx = DRAIN_TILE_X_M / w
    mpy = DRAIN_TILE_Y_M / h
    aa_x = mpx * 1.2
    aa_y = mpy * 1.2

    half_w = DRAIN_WIDTH_M * 0.5
    bay = DRAIN_BAY_LEN_M

    height = [0.0] * (w * h)
    grate_field = [0.0] * (w * h)
    slot_field = [0.0] * (w * h)

    base_h = DRAIN_RECESS_M + 0.004

    for j in range(h):
        v = (j + 0.5) / h
        y_m = (j + 0.5) * mpy
        for i in range(w):
            u = (i + 0.5) / w
            x_m = (i + 0.5) * mpx
            p = j * w + i

            across = abs(x_m - DRAIN_TILE_X_M * 0.5)
            along = pl.periodic_line_dist(y_m, bay)

            in_grate_x = pl.band_mask(across, half_w, aa_x)
            in_grate_y = pl.band_mask(along, bay * 0.5 * 0.62, aa_y)
            grate = min(in_grate_x, in_grate_y)
            grate_field[p] = grate

            # Bar pattern runs ACROSS the grate, which is the direction water
            # crosses it - the same reason a real grate's bars are transverse.
            bar_pitch = 0.030
            bar = pl.periodic_line_dist(x_m, bar_pitch)
            slot = pl.band_mask(bar, bar_pitch * 0.30, aa_x) * grate
            slot_field[p] = slot

            # Channel fall toward the grate: the concrete slopes in, so the
            # normal map carries a real gradient rather than a flat plate.
            fall = 0.0
            if across > half_w:
                t = min(1.0, (across - half_w) / (DRAIN_TILE_X_M * 0.5 - half_w))
                fall = t * DRAIN_CHANNEL_FALL_M

            undul = pl.fbm(u, v, 4, 3, DRAIN_SEED + 1) - 0.5
            hgt = base_h - fall + undul * 0.0010
            hgt -= grate * DRAIN_RECESS_M
            hgt += slot * 0.004        # bars stand proud of the slot floor
            height[p] = hgt

    normal_bytes = pl.normals_from_height(height, w, h, mpx, 1.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Drain_Normal.png"),
                 w, h, normal_bytes, 2)

    height_span = pl.write_height_png(
        os.path.join(out_dir, "T_Pavement_Drain_Height.png"), height, w, h)

    ao = pl.ao_from_height(height, w, h, mpx, 0.025, 7.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Drain_AO.png"),
                 w, h, _ao_rgba(ao), 6)

    albedo = pl.Canvas(w, h, DRAIN_TILE_X_M, DRAIN_TILE_Y_M)
    rough = pl.Canvas(w, h, DRAIN_TILE_X_M, DRAIN_TILE_Y_M)
    for j in range(h):
        v = (j + 0.5) / h
        for i in range(w):
            u = (i + 0.5) / w
            p = j * w + i
            grate = grate_field[p]
            slot = slot_field[p]

            concrete = pl.mix_rgb(
                DRAIN_CONCRETE_RGB, (0.30, 0.298, 0.292),
                max(0.0, pl.fbm(u, v, 22, 3, DRAIN_SEED + 2) - 0.62) * 2.0)
            # Silt collects in the channel; that is the read that says "drain"
            # more than the grate itself does.
            concrete = pl.mix_rgb(concrete, (0.20, 0.19, 0.17),
                                  pl.band_mask(abs(u * DRAIN_TILE_X_M - DRAIN_TILE_X_M * 0.5),
                                               half_w * 2.2, aa_x * 3.0) * 0.22)

            rust = max(0.0, pl.fbm(u, v, 16, 4, DRAIN_SEED + 3) - 0.60) * 2.4
            if rust > 1.0:
                rust = 1.0
            iron = pl.mix_rgb(GRATE_RGB, GRATE_RUST_RGB, rust)

            rgb = pl.mix_rgb(concrete, iron, grate)
            rgb = pl.mix_rgb(rgb, (0.03, 0.03, 0.03), slot)
            albedo.set(i, j, rgb)

            r = pl.mix(DRAIN_ROUGH_CONCRETE, DRAIN_ROUGH_GRATE, grate)
            r = pl.mix(r, 0.92, rust * grate)
            r = pl.mix(r, 0.55, slot)
            rough.set(i, j, (0.0, r, 0.0))

    pl.write_png(os.path.join(out_dir, "T_Pavement_Drain_Albedo.png"),
                 w, h, albedo.data, 2)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Drain_Roughness.png"),
                 w, h, rough.data, 2)

    # Metallic: iron inside the grate footprint, concrete outside it.
    gloss = bytearray(w * h * 4)
    for p in range(w * h):
        o = p * 4
        m = pl._byte(grate_field[p])
        gloss[o + 0] = m
        gloss[o + 1] = m
        gloss[o + 2] = m
        gloss[o + 3] = 255 - rough.data[p * 3 + 1]
    pl.write_png(os.path.join(out_dir, "T_Pavement_Drain_MetallicGloss.png"),
                 w, h, gloss, 6)

    print("DRAIN_SIZE=%dx%d" % (w, h))
    print("DRAIN_TILE_M=%.2f x %.2f" % (DRAIN_TILE_X_M, DRAIN_TILE_Y_M))
    print("DRAIN_BAY_MM=%.0f" % (DRAIN_BAY_LEN_M * 1000.0))
    print("DRAIN_HEIGHT_RANGE_M=%.4f" % height_span)


def _ao_rgba(ao):
    n = len(ao)
    out = bytearray(n * 4)
    for p in range(n):
        o = p * 4
        out[o + 0] = 0
        out[o + 1] = ao[p]
        out[o + 2] = 0
        out[o + 3] = 255
    return out


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else \
        r"A:\Zombera\artifacts\pavement\drains"
    build(out, size=int(os.environ.get("PAVER_SIZE", "2048")))
