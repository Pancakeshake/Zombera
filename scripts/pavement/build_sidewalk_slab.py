"""Sidewalk slab texture set: 2.0 m square tile, one transverse expansion joint.

THE SCALE IS NOT A STYLE CHOICE, IT IS DERIVED FROM THE MESH. RoadMeshBuilder
.BuildBeveledBandMeshBetweenPolylines assigns the band's UVs as:

    U = across, 0 at the KERB-SIDE FLAT EDGE, growing toward the lot
    V = alongMeters / tile,  with tile = footpathUvWorldUnitsPerTile = 2.0 m

Measured from the live settings (RoadNetworkSettings defaults):
    bandWidth = districtInset - roadHalf + extraWidth
              = (roadHalf + 0.4 kerb + 2.0 walk) - roadHalf + 0.1 = 2.5 m
    proceduralSidewalkBevelWidthMeters = 0.3, so
    uvRoadTop = 0,  uvLotTop = (2.5 - 0.6) / 2.0 = 0.95

So the FLAT WALKABLE slab spans U in [0, 0.95] - 1.90 m - and everything outside
that is the two rolled kerb bevels, painted with negative/wrapped U. Unity's
material scale multiplies the mesh UV, so scale 0.5 makes one full texture tile
cover exactly 2.0 m of U and 2.0 m of V:

    matScale = (0.5, 0.5)    ->    2048 px / 2.0 m = 1024 px/m

That places the transverse expansion joint on the V tile boundary - i.e. every
2.0 m along every sidewalk, which is the real-world bay spacing - and puts the
longitudinal joint exactly on the visible kerb line at U = 0.  Neither joint
needs to be tuned, because both fall out of where the mesher already put its
datum.  It also means the joint does not slide when
proceduralSidewalkBevelWidthMeters changes, which the mesher's own comment calls
out as the reason U is anchored at the flat edge.

JOINT GEOMETRY (real detail, in metres, resolution-independent):
    expansion joint gap      10 mm, sealant-filled, recessed 8 mm
    edge chamfer             4 mm arris either side of the gap
    control joints          3 scored grooves across the bay, 6 mm wide
    broom finish            1.2 mm transverse drag streaks
    aggregate pits          2-9 mm, the exposed-aggregate read
"""

import math
import os
import sys

# Importable both as a Blender --python target and as a plain module, so the
# pack can be regenerated without Blender if that is ever convenient.
_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import paver_lib as pl  # noqa: E402

# ---- physical parameters -------------------------------------------------

TILE_M = 2.0            # metres covered by one tile, both axes. See module doc.
SIZE = 2048             # texels per axis -> 1024 px/m
SEED = 20261002

JOINT_GAP_HALF_M = 0.005     # 10 mm expansion joint
JOINT_DEPTH_M = 0.008        # sealant sits 8 mm below the slab top
JOINT_CHAMFER_M = 0.004      # 4 mm arris on each side of the gap
CONTROL_JOINT_COUNT = 3      # scored grooves subdividing the bay
CONTROL_JOINT_WIDTH_M = 0.006
CONTROL_JOINT_DEPTH_M = 0.0035

BROOM_AMPLITUDE_M = 0.0012   # 1.2 mm drag texture
SURFACE_UNDULATION_M = 0.0020  # slab-scale waviness, the "not quite flat" read
PIT_DEPTH_M = 0.0022

# Albedo targets. The existing sidewalk texture (fresh_concrete_67_46) measures
# mean RGB 152,151,150, so these are chosen to land on the same value - the new
# slab has to sit next to the old material without a visible step.
CONCRETE_RGB = (0.596, 0.592, 0.588)
SEALANT_RGB = (0.075, 0.073, 0.072)
STAIN_RGB = (0.40, 0.395, 0.385)

ROUGH_CONCRETE = 0.72
ROUGH_SEALANT = 0.46
ROUGH_PIT = 0.86


def build(out_dir, size=SIZE):
    os.makedirs(out_dir, exist_ok=True)
    mpt = TILE_M / size          # metres per texel

    # HEIGHT IS IN METRES, ABSOLUTE, MEASURED FROM A BASE PLANE. Not normalised
    # to [0,1]. The AO helper takes its blur radius in metres, and the normal
    # helper takes metres-per-texel, so a normalised field would silently make
    # both of them wrong by a factor of the relief depth. BASE is just large
    # enough to keep the deepest pit and the joint above zero.
    base_h = JOINT_DEPTH_M + PIT_DEPTH_M + 0.001

    height = [0.0] * (size * size)
    sealant_field = [0.0] * (size * size)   # 1 in the expansion joint gap
    score_field = [0.0] * (size * size)     # 1 in a control joint
    stain_field = [0.0] * (size * size)

    # Coverage softness for the analytic joint: one texel. Derived from the
    # resolution rather than fixed, so the joint is equally crisp at 1K and 4K.
    aa = mpt
    cj_spacing = TILE_M / (CONTROL_JOINT_COUNT + 1)

    for j in range(size):
        v = (j + 0.5) / size
        y_m = (j + 0.5) * mpt
        for i in range(size):
            u = (i + 0.5) / size
            p = j * size + i

            # --- expansion joint, on BOTH tile edges -----------------------
            # Periodic distance to the family of lines at v = 0, 1, 2... so a
            # joint is drawn at the top and bottom edge and they are the same
            # joint when the tile wraps. Drawing it once at v=0 gives a seam.
            d_joint = pl.periodic_line_dist(y_m, TILE_M)

            # The chamfer is a height RAMP over the arris, not a step: a
            # vertical wall 4 mm from a 10 mm gap is what makes a procedural
            # joint look laser-cut instead of cast.
            if d_joint < JOINT_GAP_HALF_M:
                depth = JOINT_DEPTH_M
                sealant_field[p] = 1.0
            elif d_joint < JOINT_GAP_HALF_M + JOINT_CHAMFER_M:
                t = (d_joint - JOINT_GAP_HALF_M) / JOINT_CHAMFER_M
                depth = JOINT_DEPTH_M * (1.0 - t)
            else:
                depth = 0.0

            # --- control joints -------------------------------------------
            # Scored grooves at even intervals across the bay. Shallower and
            # narrower than the expansion joint, and they never reach a tile
            # edge - that is the expansion joint's job. Driven off an explicit
            # list of interior lines rather than a periodic family, so the
            # scoring cannot stack on top of the expansion joint and read as
            # one wide groove.
            score = 0.0
            for k in range(1, CONTROL_JOINT_COUNT + 1):
                dc = abs(y_m - k * cj_spacing)
                dc = min(dc, TILE_M - dc)
                if dc < CONTROL_JOINT_WIDTH_M * 0.5 + aa:
                    m = pl.band_mask(dc, CONTROL_JOINT_WIDTH_M * 0.5, aa)
                    if m > score:
                        score = m
            score_field[p] = score

            # --- slab surface ---------------------------------------------
            # Broad undulation: a screeded slab is never flat. Low frequency and
            # low amplitude - this is what stops the normal map reading as noise.
            undul = pl.fbm(u, v, 2, 4, SEED + 1) - 0.5

            # Broom finish: FINE and strongly ANISOTROPIC. A drag broom leaves
            # streaks along the direction of travel, so the noise is stretched
            # in v and squashed in u - at 1:1 it reads as sandpaper instead.
            broom = pl.ridged(u * 6.0, v * 0.35, 48, 3, SEED + 2) - 0.5

            # Aggregate exposure and pitting, both isotropic and fine.
            grain = pl.fbm(u, v, 64, 3, SEED + 3) - 0.5
            pit = pl.fbm(u, v, 128, 2, SEED + 4)
            pit_m = max(0.0, pit - 0.72) / 0.28          # sparse, 0..1
            pit_m = pit_m * pit_m

            h = base_h
            h += undul * SURFACE_UNDULATION_M
            h += broom * BROOM_AMPLITUDE_M
            h += grain * 0.0004
            h -= pit_m * PIT_DEPTH_M
            h -= score * CONTROL_JOINT_DEPTH_M
            h -= depth

            height[p] = h

            # Stain field kept separate so albedo and AO can both use it - wet
            # curing marks and dirt collect in the same broad blotches, and
            # recomputing the noise for each map would be three times the work.
            stain_field[p] = pl.fbm(u, v, 6, 3, SEED + 5)

    # ---- normal, AO, roughness ------------------------------------------
    normal_bytes = pl.normals_from_height(height, size, size, mpt, 1.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Slab_Normal.png"),
                 size, size, normal_bytes, 2)

    # A REAL height map, which the first version of this pack did not export.
    # That omission was not cosmetic: without it the only candidate channel for
    # displacement was the normal map's ALPHA, which is a constant 255 - so a
    # displacement node fed from it applied a flat +10 mm offset to the whole
    # surface instead of cutting a joint, and the pavement rendered as a white
    # sheet floating above the ground. Height is written as a single-channel
    # grey PNG; displacement reads it as linear, and the metres-per-unit is
    # declared in the README so a material can scale it correctly.
    height_span = pl.write_height_png(
        os.path.join(out_dir, "T_Pavement_Slab_Height.png"), height, size, size)

    ao_bytes = pl.ao_from_height(height, size, size, mpt, 0.05, 7.0)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Slab_AO.png"),
                 size, size, _ao_rgba(ao_bytes), 6)

    # ---- albedo and roughness -------------------------------------------
    albedo = pl.Canvas(size, size, TILE_M, TILE_M)
    rough = pl.Canvas(size, size, TILE_M, TILE_M)
    for j in range(size):
        v = (j + 0.5) / size
        y_m = (j + 0.5) * mpt
        for i in range(size):
            u = (i + 0.5) / size
            p = j * size + i
            d_joint = pl.periodic_line_dist(y_m, TILE_M)
            sealant = sealant_field[p]
            score = score_field[p]

            # Slab colour: nominal concrete, pulled toward a darker stain in
            # broad blotches.
            #
            # The blotch FREQUENCY is the thing that matters here, and it is set
            # high (32 over a 2 m tile, so ~6 cm) on purpose. The first preview
            # render used period 6 (~33 cm blotches) and the repetition read
            # immediately: at 33 cm a blotch is a recognisable SHAPE, and a
            # recognisable shape arriving once per 2 m down a long street is a
            # pattern. At 6 cm the eye stops resolving individual blotches and
            # reads it as surface, which is the same reason real concrete looks
            # fine at this distance. Contrast is also kept low for the same
            # reason - a strong feature repeats visibly even when it is small.
            base = pl.mix_rgb(CONCRETE_RGB, STAIN_RGB,
                              max(0.0, stain_field[p] - 0.55) * 0.85)

            mottle = pl.fbm(u, v, 32, 4, SEED + 6)
            base = pl.mix_rgb(base, pl.mix_rgb(base, (0.44, 0.435, 0.428), 0.30),
                              max(0.0, mottle - 0.58) * 1.1)

            # The joint is painted in this order, and the order is what makes
            # it read correctly: a dark stain line in the chamfer, then the
            # sealant ON TOP in the gap, so the gap can never be overwritten by
            # the chamfer tint it sits inside.
            in_chamfer = pl.band_mask(d_joint, JOINT_GAP_HALF_M + JOINT_CHAMFER_M, aa)
            rgb = pl.mix_rgb(base, (0.33, 0.325, 0.32), in_chamfer * 0.55)
            rgb = pl.mix_rgb(rgb, pl.mix_rgb(rgb, (0.30, 0.295, 0.29), 0.5), score * 0.8)
            rgb = pl.mix_rgb(rgb, SEALANT_RGB, sealant)
            albedo.set(i, j, rgb)

            # Roughness: concrete is rough, sealant is glossy, pits are rougher
            # than the field. Written to GREEN because that is where URP Lit
            # expects roughness in a channel-packed map.
            r = ROUGH_CONCRETE
            r = pl.mix(r, ROUGH_CONCRETE - 0.06, max(0.0, mottle - 0.5))
            r = pl.mix(r, ROUGH_PIT, pl.fbm(u, v, 128, 2, SEED + 4) * 0.35)
            r = pl.mix(r, ROUGH_SEALANT, sealant)
            rough.set(i, j, (0.0, r, 0.0))

    pl.write_png(os.path.join(out_dir, "T_Pavement_Slab_Albedo.png"),
                 size, size, albedo.data, 2)
    pl.write_png(os.path.join(out_dir, "T_Pavement_Slab_Roughness.png"),
                 size, size, rough.data, 2)

    # MetallicGloss for URP Lit: B = metallic (0), A = smoothness (1 - rough).
    gloss = bytearray(size * size * 4)
    rd = rough.data
    for p in range(size * size):
        o = p * 4
        gloss[o + 0] = 0
        gloss[o + 1] = 0
        gloss[o + 2] = 0
        gloss[o + 3] = 255 - rd[p * 3 + 1]
    pl.write_png(os.path.join(out_dir, "T_Pavement_Slab_MetallicGloss.png"),
                 size, size, gloss, 6)

    _write_readme(out_dir, height)
    print("PAVEMENT_SLAB_SIZE=%d" % size)
    print("PAVEMENT_SLAB_TILE_M=%.3f" % TILE_M)
    print("PAVEMENT_SLAB_PX_PER_M=%.1f" % (size / TILE_M))
    print("PAVEMENT_SLAB_JOINT_MM=%.1f" % (JOINT_GAP_HALF_M * 2000.0))
    print("PAVEMENT_SLAB_HEIGHT_RANGE_M=%.4f" % height_span)
    print("PAVEMENT_SLAB_DONE")


def _ao_rgba(ao):
    """AO as RGBA with occlusion in the GREEN channel (URP Lit convention)."""
    n = len(ao)
    out = bytearray(n * 4)
    for p in range(n):
        o = p * 4
        out[o + 0] = 0
        out[o + 1] = ao[p]
        out[o + 2] = 0
        out[o + 3] = 255
    return out


def _write_readme(out_dir, height):
    span = max(height) - min(height)
    text = (
        "Zombera pavement - sidewalk slab set\n"
        "====================================\n\n"
        "Generated by scripts/pavement/build_sidewalk_slab.py at %d px.\n\n"
        "TILE: %.2f m x %.2f m  ->  %.0f px/m\n\n"
        "UNITY MATERIAL SETTINGS (these are not optional - the joints are only\n"
        "at the right spacing if they match the mesh UV the band mesher emits):\n\n"
        "    _BaseMap scale     (0.5, 0.5)\n"
        "    _BumpMap scale     (0.5, 0.5)\n"
        "    _OcclusionMap scale(0.5, 0.5)\n"
        "    _MetallicGlossMap scale (0.5, 0.5)\n\n"
        "Derivation: RoadMeshBuilder maps V = alongMetres / 2.0, so scale 0.5\n"
        "makes one tile 2.0 m along the path. U is 0 at the kerb-side flat edge\n"
        "and 0.95 at the lot-side flat edge over a 1.90 m flat slab, so the same\n"
        "0.5 puts the longitudinal joint on the visible kerb line.\n\n"
        "MAP NOTES:\n"
        "  Albedo          sRGB, no alpha\n"
        "  Normal          tangent space, OpenGL (Y+ up). Import as NormalMap.\n"
        "  Roughness       linear, roughness in GREEN\n"
        "  AO              linear, occlusion in GREEN\n"
        "  MetallicGloss   linear, smoothness in ALPHA, metallic 0\n"
        "                  (URP Lit reads _MetallicGlossMap exactly this way,\n"
        "                   so this one asset covers both slots)\n"
        "  Height          linear single-channel. HEIGHT_RANGE_M below is the\n"
        "                  real relief the 0-255 range spans. Drive a Unity\n"
        "                  Height Map or a Blender Displacement with\n"
        "                  scale = HEIGHT_RANGE_M and midlevel = 0.\n\n"
        "HEIGHT_RANGE_M = %.4f\n"
        % (SIZE, TILE_M, TILE_M, SIZE / TILE_M, span)
    )
    with open(os.path.join(out_dir, "README.txt"), "w") as fh:
        fh.write(text)


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else \
        r"A:\Zombera\artifacts\pavement\sidewalk-slab"
    build(out)
