"""
Parametric brick-base + pointed-iron-railing wall kit.

WHY A SCRIPT AND NOT HAND-SCULPTED MCP CALLS: the piece is parametric (brick
fraction, railing fraction, module length, bar pitch, finial size). A script is
re-runnable and diffable; a hand-sculpt is not, and every tweak would be a
manual edit that nobody can reproduce.

THE 1/4 + 3/4 SPLIT IS EXACT, not decorative:

    H_TOTAL = 1.80 m   H_BRICK = 0.45 m (= 1/4)   H_RAIL = 1.35 m (= 3/4)

H_RAIL is measured from the top of the brick (0.45) to the tip of the finials
(1.80), so "three quarters of the wall is pointed metal railing" is true of the
geometry and stays true if H_TOTAL moves - both are derived, never typed twice.

CONTRACT THIS OUTPUT MUST SATISFY (lifted from build_fence_kit.py, which took it
from CityPrefabResidentialLotBuilder.Fences.cs):

  * PIVOT AT BASE CENTRE - z=0 is the foot of the wall. The placer sets the
    transform position to ground height and the mesh must sit on it.
  * LENGTH ALONG LOCAL X, height Y, thickness Z (in Blender's Z-up frame), so
    the exported FBX lands in Unity as X=length, Y=height, Z=thickness.
  * RENDERER-BOUNDS X == MODULE PITCH EXACTLY. The placer measures piece length
    as |SnapSocket_Right.x - SnapSocket_Left.x| and FALLS BACK to renderer bounds
    X when sockets are absent. This kit writes no sockets, so bounds ARE the
    contract: anything overhanging in X silently spaces every piece too far.
    This is why the wall coping overhangs in Y only, and why the pier on the
    panel's leading edge is budgeted at its CAP width rather than its shaft
    width - see PIER_SPAN.
  * ONE RENDERER PER PIECE. Fences are already 51,435 of the world's 130,178
    renderers; posts and bars are welded into the panel mesh on purpose.

MODES - and the second one is why this file is shaped the way it is:

  Headless (safe, nothing to lose):
      blender --background --factory-startup --python build_wall_rail_kit.py

  Through BlenderMCP execute_code, into a LIVE GUI SESSION:
      python scripts/blender_mcp_client.py exec --file scripts/blender/build_wall_rail_kit.py

  In the live case BLENDER_IS_SOMEBODY_ELSE'S_SESSION. The obvious idiom,
  bpy.ops.wm.read_factory_settings(use_empty=True), would DESTROY whatever the
  artist has open (measured: the session this was written in had a UMA character
  and a katana in it). So in GUI mode the kit is built into a throwaway scene
  which is removed again, and the artist's scene is restored. Nothing is ever
  saved to disk but the FBX.

Run the preview sheet afterwards with preview_wall_rail_kit.py, which renders by
RE-IMPORTING the FBX so the picture doubles as a round-trip test.
"""

import bpy
import bmesh
import json
import os
import sys


# ---------------------------------------------------------------- material slots

SLOT_BRICK = 0
SLOT_STONE = 1
SLOT_IRON = 2

# One brick long x one course high, INCLUDING the mortar joint (215 mm brick +
# 10 mm joint = 76 mm course). Baked into the UVs so a brick texture lands at
# true size instead of being stretched to whatever the wall happens to be.
BRICK_MODULE_U = 0.215
BRICK_MODULE_V = 0.076


# ---------------------------------------------------------------- kit dimensions

H_TOTAL = 1.80
H_BRICK = H_TOTAL * 0.25          # 0.450 - exactly one quarter
H_RAIL = H_TOTAL - H_BRICK        # 1.350 - exactly three quarters

# Brick plinth, in three reads: a wider footing, the shaft, then a coping that
# overhangs. A plain box reads as a concrete kerb; the footing and the coping are
# what make it read as BRICKWORK at gameplay distance.
FOOT_H = 0.080
FOOT_T = 0.290
SHAFT_T = 0.230                   # one brick 215 mm + joints
COPING_H = 0.060
COPING_T = 0.290

Z_FOOT_TOP = FOOT_H                     # 0.080
Z_SHAFT_TOP = H_BRICK - COPING_H        # 0.390
Z_BRICK_TOP = H_BRICK                   # 0.450

# Railing. Bar and finial sizes are laid out FROM THE TOP DOWN (top_z -> finial
# -> collar -> bar top) so the spike always ends exactly on H_TOTAL no matter how
# tall the railing section is.
RAIL_T = 0.050
RAIL_BOT_H = 0.050
RAIL_TOP_H = 0.060
RAIL_TOP_DROP = 0.040             # gap between bar top and top rail
BAR_W = 0.016
BAR_PITCH = 0.120
COLLAR_W = 0.030
COLLAR_H = 0.030
FINIAL_W = 0.030
FINIAL_H = 0.070                  # 0.030 wide x 0.070 tall - a 2.3:1 spear

RAIL_SINK = 0.010                 # bars/rails start below the coping surface

# Pier budget. The pier consumes PIER_SPAN of the pitch, not PIER_W, because its
# CAP is the widest part and the X-bounds contract is measured on the whole mesh.
PIER_W = 0.450
PIER_CAP_OVER = 0.045
PIER_FOOT_OVER = 0.035
PIER_SPAN = PIER_W + PIER_CAP_OVER * 2      # 0.540

# How far a railing's BARS stand back from the ends of their run.
#
# This is PIER_CAP_OVER, and that is not a coincidence: a pier's cap overhangs its
# shaft by exactly this much, and the cap occupies z 1.66-1.80 - the same band as
# the collars (1.70-1.73) and finials (1.73-1.80). So a bar field that ran to the
# very end of a panel would drive its spikes straight through the neighbouring
# cap. Setting the inset from the cap's own overhang means the two can never
# collide, whatever the cap size becomes later.
#
# Applied to EVERY railing run in the kit, not just the pier panels, so a run
# looks identical no matter how the pieces are ordered.
BAR_END_INSET = PIER_CAP_OVER

PIER_GATE_W = 0.500
PIER_GATE_CAP_OVER = 0.055
PIER_GATE_SPAN = PIER_GATE_W + PIER_GATE_CAP_OVER * 2
PIER_GATE_H = 2.10                # gate posts stand proud of the 1.80 run

GATE_FRAME = 0.070
GATE_LIFT = 0.050                 # underside clearance - a gate must swing
GATE_DROP = 0.050                 # top sits below the wall's, same reason


# ---------------------------------------------------------------- mesh emitter

class Emitter:
    """
    Accumulates vertices and faces, TAGGING EVERY FACE WITH ITS MATERIAL SLOT.

    The fence kit assigned its second slot by a geometric predicate
    (CHAIN_MESH_MAX_DEPTH) and documented why: a face-index range is at the mercy
    of the normal-recalculation pass. That predicate worked because chain-link had
    exactly two surfaces that differed 2.5x in depth. THIS kit has three surfaces
    on one piece (brick, stone coping, iron) and they do not separate on any
    single axis - the coping and the brick share a Z plane at 0.390, and the iron
    bottom rail overlaps the coping in Y.

    So the tag is decided AT BUILD TIME by the function that emits the face, which
    is the only place that actually knows, and never re-derived afterwards.
    build_object() refuses to continue if the tag count and the polygon count
    disagree, so this can fail loudly rather than silently mis-assigning slots.
    """

    def __init__(self):
        self.v = []
        self.f = []
        self.fm = []

    def box(self, x0, x1, y0, y1, z0, z1, mat):
        """Axis-aligned box. Winding is fixed later by recalc_face_normals."""
        i = len(self.v)
        self.v.extend([
            (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
            (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
        ])
        for quad in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
                     (2, 3, 7, 6), (3, 0, 4, 7), (1, 2, 6, 5)):
            self.f.append(tuple(i + k for k in quad))
            self.fm.append(mat)

    def pyramid(self, cx, cy, z0, z1, size, mat):
        """
        Four-sided spike: square base at z0, apex at z1. This is the whole point
        of the piece - a railing of flat-topped bars reads as a cattle grid, and
        the spike is what makes it read as a wall you do not climb.
        """
        h = size * 0.5
        i = len(self.v)
        self.v.extend([
            (cx - h, cy - h, z0), (cx + h, cy - h, z0),
            (cx + h, cy + h, z0), (cx - h, cy + h, z0),
            (cx, cy, z1),
        ])
        self.f.append((i + 0, i + 1, i + 2, i + 3))
        self.fm.append(mat)
        for a, b in ((0, 1), (1, 2), (2, 3), (3, 0)):
            self.f.append((i + a, i + b, i + 4))
            self.fm.append(mat)


# ---------------------------------------------------------------- kit pieces

def brick_base(em, x0, x1, foot_x0=None, foot_x1=None):
    """
    Footing, shaft and coping across a span.

    The coping overhangs in Y ONLY. An overhang in X would push the piece past its
    pitch and break the renderer-bounds contract the placer's fallback depends on
    - the same trap the chain-link post cap hit in the fence kit, where the fix
    was to overhang in +X and depth but never in -X. Here it is simplest to
    overhang in neither.

    `foot_x0` / `foot_x1` let the FOOTING stop short of the shaft at either end.
    Where a wall runs into a pier, the pier's own footing is wider than its shaft,
    so the wall's footing has to stop at the pier's FOOT face while the shaft and
    coping reach the pier's SHAFT face. Without the split the two footings overlap
    at z=0.08 with coplanar upward faces and z-fight along the joint.
    """
    fx0 = x0 if foot_x0 is None else foot_x0
    fx1 = x1 if foot_x1 is None else foot_x1
    em.box(fx0, fx1, -FOOT_T * 0.5, FOOT_T * 0.5, 0.0, Z_FOOT_TOP, SLOT_BRICK)
    em.box(x0, x1, -SHAFT_T * 0.5, SHAFT_T * 0.5, Z_FOOT_TOP, Z_SHAFT_TOP, SLOT_BRICK)
    em.box(x0, x1, -COPING_T * 0.5, COPING_T * 0.5, Z_SHAFT_TOP, Z_BRICK_TOP, SLOT_STONE)


def railing(em, x0, x1, base_z, top_z, sink=0.0, bar_inset=0.0):
    """
    A run of pointed railing: bottom rail, top rail, and evenly spaced bars
    carrying a collar and a spear finial each.

    Laid out TOP-DOWN so the spike tip lands exactly on top_z. Bar count is
    rounded from the span and then CENTRED, so the end margins stay equal instead
    of the run drifting half a bar off-centre on odd spans.

    The RAILS run the full x0..x1 so they butt whatever the run meets, but the
    BARS are inset by `bar_inset` - see BAR_END_INSET for why that has to happen.
    """
    field0, field1 = x0 + bar_inset, x1 - bar_inset
    span = field1 - field0
    n = max(2, int(span / BAR_PITCH + 0.5))
    used = (n - 1) * BAR_PITCH
    cursor = field0 + (span - used) * 0.5

    foot = base_z - sink
    bar_top = top_z - FINIAL_H - COLLAR_H
    top_rail_z1 = bar_top - RAIL_TOP_DROP
    top_rail_z0 = top_rail_z1 - RAIL_TOP_H

    em.box(x0, x1, -RAIL_T * 0.5, RAIL_T * 0.5, foot, foot + RAIL_BOT_H, SLOT_IRON)
    em.box(x0, x1, -RAIL_T * 0.5, RAIL_T * 0.5, top_rail_z0, top_rail_z1, SLOT_IRON)

    for i in range(n):
        cx = cursor + i * BAR_PITCH
        em.box(cx - BAR_W * 0.5, cx + BAR_W * 0.5, -BAR_W * 0.5, BAR_W * 0.5,
               foot, bar_top, SLOT_IRON)
        # The collar is nearly 2x the bar, so the finial reads as a separate
        # fitting rather than as the bar tapering off.
        em.box(cx - COLLAR_W * 0.5, cx + COLLAR_W * 0.5,
               -COLLAR_W * 0.5, COLLAR_W * 0.5,
               bar_top, bar_top + COLLAR_H, SLOT_IRON)
        em.pyramid(cx, 0.0, bar_top + COLLAR_H, top_z, FINIAL_W, SLOT_IRON)


def brick_pier(em, cx, height, w=PIER_W, cap_over=PIER_CAP_OVER,
               foot_over=PIER_FOOT_OVER):
    """
    Square brick pier with a two-step cap.

    The cap steps IN to a smaller top slab rather than just overhanging: a cap
    that is one overhanging box reads as a mushroom from gameplay distance, and
    the second step is what gives it a cornice. Foot, shaft, cap and top slab all
    sit concentric on (cx, 0).
    """
    fw = w + foot_over * 2
    em.box(cx - fw * 0.5, cx + fw * 0.5, -fw * 0.5, fw * 0.5,
           0.0, FOOT_H, SLOT_BRICK)

    shaft_top = height - 0.140
    em.box(cx - w * 0.5, cx + w * 0.5, -w * 0.5, w * 0.5,
           FOOT_H, shaft_top, SLOT_BRICK)

    cw = w + cap_over * 2
    em.box(cx - cw * 0.5, cx + cw * 0.5, -cw * 0.5, cw * 0.5,
           shaft_top, height - 0.040, SLOT_STONE)

    tw = w + 0.020
    em.box(cx - tw * 0.5, cx + tw * 0.5, -tw * 0.5, tw * 0.5,
           height - 0.040, height, SLOT_STONE)


def piece_panel(pitch):
    """The module as asked for: brick plinth, pointed railing on top."""
    em = Emitter()
    half = pitch * 0.5
    brick_base(em, -half, half)
    railing(em, -half, half, Z_BRICK_TOP, H_TOTAL, sink=RAIL_SINK,
            bar_inset=BAR_END_INSET)
    return em


def piece_panel_pier(pitch):
    """
    Panel with a brick pier at its CENTRE, wall and railing to either side.

    THE PIER IS CENTRED, AND THAT IS LOAD-BEARING. An earlier version put it on
    the LEADING edge, by analogy with the paling panel's post. That does not work
    for a pier, because a pier's CAP is wider than its SHAFT and the cap only
    exists between z=1.66 and z=1.80. Budgeting the leading edge at the cap width
    meant the first 45 mm of the piece was cap-width but shaft-sized-nothing, so:

      * inside the piece, the wall started 45 mm past the shaft - fixed by
        starting the wall at the shaft face instead; but
      * ACROSS a piece boundary, the previous piece's wall ended at the pitch
        line while this piece's shaft only began 45 mm later. Sectioning an
        assembled run showed the remaining slot exactly (x measured from the
        boundary, 5 mm step):

            z=0.15  ###...###.........#####
                    ^wall ends 3.00  ^^^ 45 mm   ^pier shaft 3.05

    Centring the pier removes the whole class of problem: both ends of the piece
    are plain wall, so every boundary in a run is wall-meets-wall and the cap
    overhangs symmetrically INTO the piece's own two panels, where BAR_END_INSET
    keeps the spikes clear of it. Nothing has to be filled by a neighbour.
    """
    em = Emitter()
    half = pitch * 0.5

    brick_pier(em, 0.0, H_TOTAL)

    shaft_l = -PIER_W * 0.5
    shaft_r = PIER_W * 0.5
    foot_l = shaft_l - PIER_FOOT_OVER
    foot_r = shaft_r + PIER_FOOT_OVER

    brick_base(em, -half, shaft_l, foot_x1=foot_l)
    brick_base(em, shaft_r, half, foot_x0=foot_r)

    railing(em, -half, shaft_l, Z_BRICK_TOP, H_TOTAL, sink=RAIL_SINK,
            bar_inset=BAR_END_INSET)
    railing(em, shaft_r, half, Z_BRICK_TOP, H_TOTAL, sink=RAIL_SINK,
            bar_inset=BAR_END_INSET)
    return em


def piece_pier(height=H_TOTAL, w=PIER_W, cap_over=PIER_CAP_OVER):
    """Standalone pier: terminates a run and marks every joint."""
    em = Emitter()
    brick_pier(em, 0.0, height, w=w, cap_over=cap_over)
    return em


def piece_rail_only(pitch):
    """
    Railing with no brick under it, standing on zero. For capping a retaining
    wall or any masonry the kit did not build.
    """
    em = Emitter()
    half = pitch * 0.5
    railing(em, -half, half, 0.0, H_TOTAL, bar_inset=BAR_END_INSET)
    return em


def piece_gate(pitch):
    """
    Matching gate: same bar pitch and same finials as the panels, so a gate left
    open still reads as part of the run.

    It is lifted GATE_LIFT off zero and stopped GATE_DROP below the wall top.
    Both clearances are load-bearing rather than cosmetic: a gate whose bottom
    rail sits on the ground line, or whose frame grazes the wall's coping, cannot
    be animated open without visible interpenetration. The stiles stop at the top
    rail so the bars and their spikes rise clear of the frame, which is what
    makes it read as a gate and not as another panel.
    """
    em = Emitter()
    half = pitch * 0.5
    top = H_TOTAL - GATE_DROP
    inner0, inner1 = -half + GATE_FRAME, half - GATE_FRAME

    railing(em, inner0, inner1, GATE_LIFT, top)

    stile_top = top - FINIAL_H - COLLAR_H - RAIL_TOP_DROP
    em.box(-half, -half + GATE_FRAME, -RAIL_T * 0.5, RAIL_T * 0.5,
           GATE_LIFT, stile_top, SLOT_IRON)
    em.box(half - GATE_FRAME, half, -RAIL_T * 0.5, RAIL_T * 0.5,
           GATE_LIFT, stile_top, SLOT_IRON)
    return em


# ---------------------------------------------------------------- mesh -> object

def make_materials():
    """
    Three slots, one per surface, with names explicit rather than derived.

    The fence kit learned this one the hard way: deriving the material name from
    the object name gave the paling "M_FenceKit_3m" and gave the sheet AND
    chain-link both "M_FenceKit_4m", silently sharing one Unity material across
    two unrelated surfaces. These names are literal and shared across the whole
    kit on purpose, so Unity imports one brick material for every brick face.
    """
    specs = [
        ("M_WallKit_Brick", (0.400, 0.235, 0.185), 0.85, 0.00),
        ("M_WallKit_Coping", (0.615, 0.600, 0.560), 0.80, 0.00),
        ("M_WallKit_Iron", (0.085, 0.085, 0.092), 0.45, 0.85),
    ]
    mats = []
    for name, colour, rough, metal in specs:
        mat = bpy.data.materials.get(name)
        if mat is None:
            mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = colour + (1.0,)
            bsdf.inputs["Roughness"].default_value = rough
            bsdf.inputs["Metallic"].default_value = metal
        mats.append(mat)
    return mats


def apply_uvs(me):
    """
    World-space box projection, at a PER-SLOT scale.

    The fence kit used one tile for everything because it had one tiling surface.
    Here the brick needs its UVs at true brick module or a brick texture arrives
    stretched by whatever the plinth happens to measure, while the iron must stay
    at 1 unit = 1 m or its texture crawls. Slot is read back off the polygon,
    which survives the bmesh round-trip above.
    """
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        if poly.material_index == SLOT_BRICK:
            su, sv = BRICK_MODULE_U, BRICK_MODULE_V
        else:
            su, sv = 1.0, 1.0
        for li in poly.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            if ax >= ay and ax >= az:
                u, w = co.y, co.z
            elif ay >= az:
                u, w = co.x, co.z
            else:
                u, w = co.x, co.y
            uv.data[li].uv = (u / su, w / sv)


def build_object(scene, name, em, mats):
    """One mesh object, materials tagged, normals recalculated, UVs projected."""
    me = bpy.data.meshes.new(name)
    me.from_pydata(em.v, [], em.f)
    me.update()

    for mat in mats:
        me.materials.append(mat)

    if len(me.polygons) != len(em.fm):
        raise RuntimeError(
            "%s: built %d polygons but tagged %d material slots - refusing to "
            "assign slots positionally" % (name, len(me.polygons), len(em.fm)))
    for poly, slot in zip(me.polygons, em.fm):
        poly.material_index = slot

    # Assigned BEFORE validate(): if validate drops a degenerate face it takes
    # that polygon's slot with it, whereas assigning afterwards would shift every
    # slot past the hole by one.
    me.validate(verbose=False)
    me.update()

    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()

    apply_uvs(me)

    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


# ---------------------------------------------------------------- scene plumbing

def scene_objects(scene):
    return [ob for ob in scene.collection.objects]


def clear_scene(scene):
    for ob in scene_objects(scene):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)


def purge_scene(scene):
    """
    Remove the throwaway scene and everything it owned.

    The users == 0 guards are the safety property: a datablock the artist's own
    scene still references cannot be removed by this, so a live session can only
    lose what this build created.
    """
    clear_scene(scene)
    for mat in list(bpy.data.materials):
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    bpy.data.scenes.remove(scene)


def export_fbx(scene, ob, path):
    for other in scene_objects(scene):
        other.select_set(False)
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob

    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        object_types={"MESH"},
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        bake_space_transform=False,
    )
    ob.select_set(False)


# ---------------------------------------------------------------- main

def pieces():
    """
    (name, geometry, slots) in kit order.

    One module height for the whole kit: every panel and pier is exactly H_TOTAL
    tall so the styles are interchangeable mid-run and read as one wall system.
    The gate is the single exception and it is deliberate rather than sloppy - it
    must be shorter than the wall it swings through.
    """
    return [
        ("Wall_BrickRail_3m", piece_panel(3.0)),
        ("Wall_BrickRail_Half_1m5", piece_panel(1.5)),
        ("Wall_BrickRail_Pier_3m", piece_panel_pier(3.0)),
        ("Wall_BrickPier", piece_pier(H_TOTAL, PIER_W, PIER_CAP_OVER)),
        ("Wall_BrickPier_Gate", piece_pier(PIER_GATE_H, PIER_GATE_W, PIER_GATE_CAP_OVER)),
        ("Wall_BrickRail_Gate_3m", piece_gate(3.0)),
        ("Wall_Rail_3m", piece_rail_only(3.0)),
    ]


def build_all(scene, out_dir):
    mats = make_materials()
    manifest = []

    for name, em in pieces():
        clear_scene(scene)
        ob = build_object(scene, name, em, mats)

        fbx = os.path.join(out_dir, name + ".fbx")
        export_fbx(scene, ob, fbx)

        me = ob.data
        xs = [v.co.x for v in me.vertices]
        ys = [v.co.y for v in me.vertices]
        zs = [v.co.z for v in me.vertices]
        size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

        slots = {}
        for poly in me.polygons:
            slots[poly.material_index] = slots.get(poly.material_index, 0) + 1

        expected_pitch = PITCH_BY_NAME.get(name)
        manifest.append({
            "name": name,
            "verts": len(me.vertices),
            "tris": sum(len(p.vertices) - 2 for p in me.polygons),
            "size_x": round(size[0], 4),
            "size_y": round(size[1], 4),
            "size_z": round(size[2], 4),
            "base_z": round(min(zs), 4),
            "slots": len(me.materials),
            "faces_per_slot": {str(k): slots[k] for k in sorted(slots)},
            "pitch_expect": expected_pitch,
            "pitch_ok": (expected_pitch is None or
                         abs(size[0] - expected_pitch) < 1e-6),
            "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
        })
        print("PIECE %-26s verts=%-5d faces/slot=%-22s size=(%.3f, %.3f, %.3f) pitchOK=%s" % (
            name, len(me.vertices),
            ",".join("%d:%d" % (k, slots[k]) for k in sorted(slots)),
            size[0], size[1], size[2],
            expected_pitch is None or abs(size[0] - expected_pitch) < 1e-6))

    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({"pieces": manifest, "h_total": H_TOTAL,
                   "h_brick": H_BRICK, "h_rail": H_RAIL}, fh, indent=2)

    bad = [p["name"] for p in manifest if not p["pitch_ok"]]
    print("KIT_PIECES=%d" % len(manifest))
    print("KIT_PITCH_VIOLATIONS=%s" % (",".join(bad) if bad else "none"))
    print("KIT_OUT=" + out_dir)
    print("KIT_DONE")
    if bad:
        print("KIT_VERDICT_FAILED")
        sys.exit(1)
    return bad


# The renderer-bounds contract, asserted per piece. None = a free-standing piece
# whose X extent is not a pitch (the piers).
PITCH_BY_NAME = {
    "Wall_BrickRail_3m": 3.0,
    "Wall_BrickRail_Half_1m5": 1.5,
    "Wall_BrickRail_Pier_3m": 3.0,
    "Wall_BrickRail_Gate_3m": 3.0,
    "Wall_Rail_3m": 3.0,
}


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\wall-rail-kit"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    os.makedirs(out_dir, exist_ok=True)

    if bpy.app.background:
        # Nothing to lose: a --factory-startup process owns its own file.
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        build_all(scene, out_dir)
        return

    # LIVE GUI SESSION. Build in a throwaway scene and put the artist's scene
    # back exactly as it was - never read_factory_settings here.
    original = bpy.context.window.scene
    temp = bpy.data.scenes.new("WallRailKit_BUILD")
    bpy.context.window.scene = temp
    print("MCP_SAFE_MODE original_scene=%r temp_scene=%r" % (original.name, temp.name))
    try:
        build_all(temp, out_dir)
    finally:
        bpy.context.window.scene = original
        purge_scene(temp)
        print("MCP_RESTORED scene=%r scenes_now=%s" % (
            bpy.context.window.scene.name,
            ",".join(s.name for s in bpy.data.scenes)))


main()
