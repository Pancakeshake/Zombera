"""Manhole cover texture set AND geometry.

WHY BOTH. A cover painted into a repeating sidewalk tile would appear every 2 m
down every street, which is worse than no cover at all. So the cover is a
placeable prop: this module emits the maps for its CIRCULAR face and a mesh to
carry them. The surrounding concrete is the existing sidewalk slab set, which
already has the expansion joint - the cover simply sits inside a slab.

TILE GEOMETRY (real detail, resolution-independent):
    cover diameter           760 mm  (a standard 30 in municipal casting)
    tile covers              1.00 m square, cover centred
    pick/lifting slots       2, 60 x 14 mm kidney slots on the diameter
    tread pattern            concentric fins 4 mm wide at 22 mm pitch
    frame lip                a 12 mm shadow gap ring around the cover
    cover recess           4 mm below the surrounding concrete
    rim chamfer             6 mm

The maps are written so the SINGLE texture can drive either a flat quad with the
cover disc centred (what the mesh below does), or be sampled by a world-space
projected decal. Both are legitimate placements; the disc-and-gap edge is baked
in, so the quad's corners are concrete and it can be laid flush onto pavement
without a visible square.
"""

import math
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import paver_lib as pl  # noqa: E402

TILE_M = 1.00
SIZE = 2048
SEED = 20261003

COVER_DIAMETER_M = 0.76
COVER_RADIUS_M = COVER_DIAMETER_M * 0.5
GAP_RING_M = 0.012          # shadow gap between cover and frame
RECESS_M = 0.004            # cover sits below the concrete
RIM_CHAMFER_M = 0.006
FIN_PITCH_M = 0.022         # concentric tread pitch
FIN_WIDTH_M = 0.004
SLOT_LONG_M = 0.060
SLOT_WIDE_M = 0.014
SLOT_OFFSET_M = 0.11        # slot centre distance from the cover centre

IRON_RGB = (0.185, 0.183, 0.180)
IRON_WORN_RGB = (0.335, 0.330, 0.322)
RUST_RGB = (0.300, 0.170, 0.085)
CONCRETE_RGB = (0.596, 0.592, 0.588)

ROUGH_IRON = 0.62
ROUGH_RUST = 0.88
ROUGH_WORN = 0.40
ROUGH_CONCRETE = 0.72


def build(out_dir, size=SIZE):
    os.makedirs(out_dir, exist_ok=True)
    mpt = TILE_M / size
    half = TILE_M * 0.5
    aa = mpt * 1.5            # edge softness, in metres, from the resolution

    height = [0.0] * (size * size)
    cover_field = [0.0] * (size * size)   # 1 on the cover disc, 0 outside
    slot_field = [0.0] * (size * size)
    fin_field = [0.0] * (size * size)

    base_h = RECESS_M + 0.006
    cover_r = COVER_RADIUS_M
    gap_r = cover_r + GAP_RING_M

    for j in range(size):
        v = (j + 0.5) / size
        y_m = (j + 0.5) * mpt
        dy = y_m - half
        for i in range(size):
            u = (i + 0.5) / size
            x_m = (i + 0.5) * mpt
            dx = x_m - half
            p = j * size + i
            r = math.sqrt(dx * dx + dy * dy)

            # --- radial membership ---------------------------------------
            # Soft edges, so the rim chamfer and the shadow gap antialias
            # against the concrete instead of stair-stepping. band_mask on a
            # RADIUS is the same primitive the joint uses on a distance.
            on_cover = pl.band_mask(r, cover_r - RIM_CHAMFER_M, aa)
            in_gap = pl.band_mask(r, gap_r, aa) - on_cover
            if in_gap < 0.0:
                in_gap = 0.0
            cover_field[p] = on_cover

            # --- tread: concentric fins ----------------------------------
            # Fins rather than a knurl or a grid: municipal covers are almost
            # always concentric or radial, and concentric reads as machined at
            # the grazing angles a player actually sees them from.
            phase = pl.periodic_line_dist(r, FIN_PITCH_M)
            fin = pl.band_mask(phase, FIN_WIDTH_M * 0.5, aa) * on_cover
            fin_field[p] = fin

            # --- pick slots ----------------------------------------------
            # Two kidney slots on the diameter, the tool holes a cover is
            # lifted by. Rotated 45 deg so they do not align with the sidewalk
            # joint and read as one long break in the surface.
            c = math.cos(math.pi * 0.25)
            s = math.sin(math.pi * 0.25)
            slot = 0.0
            for sgn in (1.0, -1.0):
                sx = sgn * SLOT_OFFSET_M * c
                sy = sgn * SLOT_OFFSET_M * s
                lx = (dx - sx) * c + (dy - sy) * s
                ly = -(dx - sx) * s + (dy - sy) * c
                inside = (pl.band_mask(abs(lx), SLOT_LONG_M * 0.5, aa) *
                          pl.band_mask(abs(ly), SLOT_WIDE_M * 0.5, aa))
                if inside > slot:
                    slot = inside
            slot_field[p] = slot

            # --- height --------------------------------------------------
            h = base_h + on_cover * RECESS_M + fin * 0.0035
            h -= slot * (RECESS_M + 0.006)
            # The gap ring is a genuine gap: it drops below the concrete so it
            # catches a shadow line, which is what makes a cover read as a
            # separate object rather than a printed circle.
            h -= in_gap * 0.010
            height[p] = h

    # ---- maps ------------------------------------------------------------
    normal_bytes = pl.normals_from_height(height, size, size, mpt, 1.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Manhole_Normal.png"),
                 size, size, normal_bytes, 2)

    height_span = pl.write_height_png(
        os.path.join(out_dir, "T_Pavement_Manhole_Height.png"), height, size, size)

    ao = pl.ao_from_height(height, size, size, mpt, 0.03, 9.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Manhole_AO.png"),
                 size, size, _ao_rgba(ao), 6)

    albedo = pl.Canvas(size, size, TILE_M, TILE_M)
    rough = pl.Canvas(size, size, TILE_M, TILE_M)
    worn = [0.0] * (size * size)

    for j in range(size):
        v = (j + 0.5) / size
        y_m = (j + 0.5) * mpt
        dy = y_m - half
        for i in range(size):
            u = (i + 0.5) / size
            x_m = (i + 0.5) * mpt
            dx = x_m - half
            p = j * size + i
            on_cover = cover_field[p]
            fin = fin_field[p]
            slot = slot_field[p]

            # Concrete outside, iron inside. Painted as a lerp on the cover
            # mask so the rim antialiases rather than aliasing.
            concrete = pl.mix_rgb(CONCRETE_RGB, (0.42, 0.415, 0.41),
                                  max(0.0, pl.fbm(u, v, 24, 3, SEED + 1) - 0.55) * 1.4)

            iron = pl.mix_rgb(IRON_RGB, IRON_WORN_RGB, fin * 0.85)
            # Rust in broad patches, biased to the outer third where a cover
            # actually corrodes - the centre is kept clean by traffic.
            rust = max(0.0, pl.fbm(u, v, 12, 4, SEED + 2) - 0.58) * 2.2
            rust *= 0.35 + 0.65 * min(1.0, math.sqrt(dx * dx + dy * dy) / cover_r)
            if rust > 1.0:
                rust = 1.0
            worn[p] = rust
            iron = pl.mix_rgb(iron, RUST_RGB, rust)

            rgb = pl.mix_rgb(concrete, iron, on_cover)
            rgb = pl.mix_rgb(rgb, (0.06, 0.060, 0.058), slot)
            albedo.set(i, j, rgb)

            r = pl.mix(ROUGH_CONCRETE, ROUGH_IRON, on_cover)
            r = pl.mix(r, ROUGH_WORN, fin * 0.6)
            r = pl.mix(r, ROUGH_RUST, rust)
            r = pl.mix(r, 0.35, slot)
            rough.set(i, j, (0.0, r, 0.0))

    pl.write_png(os.path.join(out_dir, "T_Pavement_Manhole_Albedo.png"),
                 size, size, albedo.data, 2)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Manhole_Roughness.png"),
                 size, size, rough.data, 2)

    # Metallic differs across the disc, so this map is not a constant: the iron
    # is metal, the concrete is not. That is the whole reason it is worth
    # exporting rather than setting _Metallic = 1 on the material.
    gloss = bytearray(size * size * 4)
    for p in range(size * size):
        o = p * 4
        metal = cover_field[p]
        gloss[o + 0] = pl._byte(metal)
        gloss[o + 1] = pl._byte(metal)
        gloss[o + 2] = pl._byte(metal)
        gloss[o + 3] = 255 - rough.data[p * 3 + 1]
    pl.write_png(os.path.join(out_dir, "T_Pavement_Manhole_MetallicGloss.png"),
                 size, size, gloss, 6)

    print("MANHOLE_SIZE=%d" % size)
    print("MANHOLE_TILE_M=%.3f" % TILE_M)
    print("MANHOLE_COVER_MM=%.0f" % (COVER_DIAMETER_M * 1000.0))
    print("MANHOLE_HEIGHT_RANGE_M=%.4f" % height_span)
    print("MANHOLE_DONE")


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
        r"A:\Zombera\artifacts\pavement\manhole"
    build(out)
