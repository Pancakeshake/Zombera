"""
Garage door fill panel for the arch kit - headless Blender.

WHAT THIS IS: one piece, a ribbed steel panel that fills the arch opening, so a
garage bay is Arch_Kit_Left + Arch_Kit_Right + this instead of a wall. It is NOT a
new arch - the arch kit already provides the opening, and this plugs it.

    Arch_Kit_Garage_Fill    2.50 W x 2.50 H x 0.10 T   pivot base centre

------------------------------------------------------------------------------
THE ONE NUMBER THAT MATTERS: IT MUST BE 2.50 x 2.50, EXACTLY
------------------------------------------------------------------------------
The fill has to land on the arch kit's OPENING, not on its tile, so its size is not
free - it is derived from the arch's own geometry and there is no clearance budget:

    opening width  = TILE - 2 * LEG_W = 3.00 - 2(0.25) = 2.50
    opening height = H_TOTAL - BAND_H  = 3.00 - 0.50     = 2.50

A panel even 20 mm narrow leaves a visible slot down the jamb, and one 20 mm wide
does not go in. So the size is asserted against those derived values by
verify_arch_garage.py, which also composes the piece INTO a real arch and checks the
fill's bounds land exactly on the opening's bounds.

------------------------------------------------------------------------------
WHY IT IS RIBBED RATHER THAN A FLAT SLAB
------------------------------------------------------------------------------
The brief is a "metal effect" piece. Flat steel at gameplay distance reads as a grey
rectangle and is indistinguishable from the stone band pieces; the horizontal ribs
are what make it read as a roller/sectional door. They are moulded as real geometry
rather than left to a normal map because this kit ships flat colours like every other
kit here, so there is no texture for a shader to work with.

A NOTE ON THE RIB GEOMETRY, WHICH IS MEASURED NOT GUESSED. The wall is only 100 mm
thick, so the ribs cannot be deep or they punch through the back face and stick into
whatever is behind the wall. PANEL_T is 40 mm, centred on y=0, and the ribs project
15 mm forward from it - so the whole piece stays inside the 100 mm envelope with
room to spare, and the back face stays perfectly flat against the wall plane.

------------------------------------------------------------------------------
CONTRACT (identical to build_arch_kit3.py, deliberately - same folder, same grid)
------------------------------------------------------------------------------
  * PIVOT AT BASE CENTRE. Mesh base at z=0, centred in X on its own mid-line. The
    placer sets the transform to ground height, so a piece authored at its world
    height floats.
  * LENGTH ALONG LOCAL X, height Y, thickness Z (Blender Z-up), so the FBX lands in
    Unity as X=width, Y=height, Z=thickness.
  * SLOT 0 = FRONT (+Y), SLOT 1 = BACK (-Y), tagged at build time by the emitting
    function rather than inferred. Matches SM_Wall.fbx, which assigns its two slots
    by axis.
  * T_WALL = 0.10, the measured thickness of Wall.prefab / Doorway.prefab.

    blender --background --factory-startup --python build_arch_garage.py -- --out <dir>
"""

import bpy
import bmesh
import json
import os
import sys


# ---------------------------------------------------------------- material slots

SLOT_FRONT = 0
SLOT_BACK = 1

# Faces with no side of their own - a 100 mm edge - go to the front, matching
# SM_Wall.fbx and the arch kit.
EDGE_FACE_SLOT = SLOT_FRONT

UV_TILE = 1.0


# ---------------------------------------------------------------- dimensions

T_WALL = 0.10
TILE = 3.00
LEG_W = 0.25
H_TOTAL = 3.00
BAND_H = 0.50

# DERIVED, never typed twice - see the header note.
OPENING_W = TILE - LEG_W * 2      # 2.50
OPENING_H = H_TOTAL - BAND_H      # 2.50

# The metal sheet. 40 mm, not 100: the ribs project forward from it, and the pair
# must stay inside the wall envelope so the back face sits flat on the wall plane.
PANEL_T = 0.040
RIB_OUT = 0.015                   # how far a rib stands proud of the panel face
RIB_H = 0.090                     # rib band height (the visible line is its shadow)
N_RIBS = 8                        # 8 bands over 2.50 m -> ~0.31 m pitch

# Border frame. A garage door has a perimeter frame that reads as its track and
# stiffener; without it a ribbed rectangle looks like corrugated roofing laid flat.
FRAME_W = 0.080
FRAME_T = 0.055                   # stands proud of the sheet, just under the ribs

# A pull handle, bottom centre - the detail that says "this opens" rather than
# "this is a wall".
HANDLE_W = 0.220
HANDLE_H = 0.040
HANDLE_OUT = 0.050
HANDLE_Z = 0.42                   # centre height of the handle


# ---------------------------------------------------------------- mesh emitter

class Emitter:
    """
    Accumulates vertices and faces, TAGGING EVERY FACE WITH ITS MATERIAL SLOT.

    Same mechanism as the arch kit: the tag is decided at BUILD TIME by the function
    that emits the face, which is the only place that knows which side of the wall it
    is on, and build_object() refuses to continue if the tag and polygon counts
    disagree. That is what stops a panel arriving inside out.
    """

    def __init__(self):
        self.v = []
        self.f = []
        self.fm = []

    def box(self, x0, x1, y0, y1, z0, z1):
        """Axis-aligned box. Winding is fixed later by recalc_face_normals."""
        i = len(self.v)
        self.v.extend([
            (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
            (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
        ])
        # Keyed by FACING, not by corner index: keying the front off a "z1" label
        # makes the slot depend on the vertex order above, so a later edit to that
        # list silently swaps the two materials.
        faces = [
            ("z1", (2, 3, 7, 6), SLOT_FRONT),
            ("z0", (0, 1, 5, 4), SLOT_BACK),
            ("y0", (0, 3, 2, 1), EDGE_FACE_SLOT),
            ("y1", (4, 5, 6, 7), EDGE_FACE_SLOT),
            ("x0", (0, 4, 7, 3), EDGE_FACE_SLOT),
            ("x1", (1, 2, 6, 5), EDGE_FACE_SLOT),
        ]
        for _key, quad, slot in faces:
            self.f.append(tuple(i + k for k in quad))
            self.fm.append(slot)

    def band(self, x0, x1, y0, y1, z0, z1):
        """
        A box that is EXPECTED to butt its neighbours rather than stand alone.

        Present as a named call so the rib and frame loops below read as what they
        are - a run of abutting bands - rather than as a wall of raw box() calls
        whose overlaps have to be checked by eye.
        """
        self.box(x0, x1, y0, y1, z0, z1)


# ---------------------------------------------------------------- the piece

def piece_garage_fill():
    """
    Ribbed steel panel filling the arch opening: 2.50 x 2.50 x 0.10.

    CENTRED IN X ON ITS OWN MID-LINE, spanning -1.25..+1.25, so the pivot is at the
    piece's centre like every other piece in the arch kit. An earlier version ran it
    0.00..2.50 from its left edge; that places identically once the placer sets a
    transform, but it makes the prefab's pivot sit on the panel's left edge, so the
    piece is off-centre in the Inspector and mirrors about the wrong line.

    Built as four layers on the SAME mid-line, all centred on y=0:
      1. the sheet   - PANEL_T thick, full opening size
      2. the frame   - a perimeter border standing FRAME_T proud of the sheet
      3. the ribs    - N_RIBS horizontal bands standing RIB_OUT proud
      4. the handle  - bottom centre, standing HANDLE_OUT proud

    The sheet is not inset from PANEL_T: making it thinner and pushing the ribs out
    would put the back face behind y=0 and the panel would stop sitting flat on the
    wall plane, which is the one thing a fill piece cannot do.

    THE RIBS SPAN THE FULL WIDTH, INCLUDING UNDER THE FRAME. They run the whole
    2.50 m and the frame is laid OVER them at the edges, so the ribs visibly
    terminate into the frame instead of stopping short of it with a gap. Ribs that
    stopped at the frame would leave a flat margin that reads as a different
    material at distance.
    """
    em = Emitter()
    half_t = PANEL_T * 0.5

    x0 = -OPENING_W * 0.5
    x1 = OPENING_W * 0.5

    # 1. the sheet
    em.box(x0, x1, -half_t, half_t, 0.0, OPENING_H)

    # 2. ribs, standing proud of the front face, full width
    rib_pitch = OPENING_H / N_RIBS
    for i in range(N_RIBS):
        z0 = i * rib_pitch + (rib_pitch - RIB_H) * 0.5
        em.band(x0, x1, half_t, half_t + RIB_OUT, z0, z0 + RIB_H)

    # 3. frame: two stiles and two rails, standing proud of the ribs
    ft = half_t + FRAME_T
    em.band(x0, x0 + FRAME_W, -half_t, ft, 0.0, OPENING_H)                  # left
    em.band(x1 - FRAME_W, x1, -half_t, ft, 0.0, OPENING_H)                  # right
    em.band(x0 + FRAME_W, x1 - FRAME_W, -half_t, ft, 0.0, FRAME_W)          # bottom
    em.band(x0 + FRAME_W, x1 - FRAME_W, -half_t, ft,
            OPENING_H - FRAME_W, OPENING_H)                                 # top

    # 4. handle: a flat pull, bottom centre, clear of the frame
    hz0 = HANDLE_Z - HANDLE_H * 0.5
    em.band(-HANDLE_W * 0.5, HANDLE_W * 0.5,
            half_t, half_t + HANDLE_OUT, hz0, hz0 + HANDLE_H)

    return em


# ---------------------------------------------------------------- mesh -> object

def make_materials():
    """
    Two slots, front and back, with the FRONT authored as steel.

    Metallic 0.85 with low roughness is what makes it read as metal in a URP/Lit
    context; the importer converts these to URP smoothness = 1 - roughness, so the
    Blender roughness here must stay the Blender number and not be pre-converted.

    The back stays a plain primer grey rather than matching the steel: the back face
    is the inside of the garage, and if both slots were steel there would be no way to
    see at a glance whether the split survived the trip.
    """
    specs = [
        ("M_GarageKit_Steel", (0.400, 0.420, 0.440), 0.35),
        ("M_GarageKit_Back", (0.300, 0.300, 0.310), 0.75),
    ]
    mats = []
    for name, colour, rough in specs:
        mat = bpy.data.materials.get(name)
        if mat is None:
            mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = colour + (1.0,)
            bsdf.inputs["Roughness"].default_value = rough
            # The steel slot is metallic, the primer is not - that difference is the
            # whole point of the piece, so it is set per slot rather than globally.
            bsdf.inputs["Metallic"].default_value = 0.85 if "Steel" in name else 0.0
        mats.append(mat)
    return mats


def apply_uvs(me):
    """
    World-space box projection at UV_TILE, so a texture lands at true size and lines
    up across the ribs rather than restarting at every band.
    """
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            if ax >= ay and ax >= az:
                u, w = co.y, co.z
            elif ay >= az:
                u, w = co.x, co.z
            else:
                u, w = co.x, co.y
            uv.data[li].uv = (u / UV_TILE, w / UV_TILE)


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

    # BEFORE validate(): if validate drops a degenerate face it takes that polygon's
    # slot with it, whereas assigning afterwards shifts every slot past the hole.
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

PIECE_NAME = "Arch_Kit_Garage_Fill"

# The size is DERIVED from the arch it fills, so it is written once in the header and
# asserted here against those same expressions.
EXPECT_W = OPENING_W
EXPECT_H = OPENING_H


def build_all(scene, out_dir):
    mats = make_materials()

    clear_scene(scene)
    em = piece_garage_fill()
    ob = build_object(scene, PIECE_NAME, em, mats)

    fbx = os.path.join(out_dir, PIECE_NAME + ".fbx")
    export_fbx(scene, ob, fbx)

    me = ob.data
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

    slots = {}
    for poly in me.polygons:
        slots[poly.material_index] = slots.get(poly.material_index, 0) + 1

    width_ok = abs(size[0] - EXPECT_W) < 1e-6
    height_ok = abs(size[2] - EXPECT_H) < 1e-6
    thickness_ok = abs(size[1] - (PANEL_T + max(RIB_OUT, FRAME_T, HANDLE_OUT)
                                 + PANEL_T * 0.5)) < 0.02
    base_ok = abs(min(zs)) < 1e-6
    centred_ok = abs(min(xs) + max(xs)) < 1e-6
    two_sided = SLOT_FRONT in slots and SLOT_BACK in slots

    print("PIECE %-22s verts=%-4d faces/slot=%-12s size=(%.3f, %.3f, %.3f)" % (
        PIECE_NAME, len(me.vertices),
        ",".join("%d:%d" % (k, slots[k]) for k in sorted(slots)),
        size[0], size[1], size[2]))
    print("  widthOK=%s (%.4f want %.4f)" % (width_ok, size[0], EXPECT_W))
    print("  heightOK=%s (%.4f want %.4f)" % (height_ok, size[2], EXPECT_H))
    print("  baseOK=%s  centredOK=%s  twoSided=%s  depthIOK=%s (%.4f <= %.4f)" % (
        base_ok, centred_ok, two_sided, size[1] <= T_WALL, size[1], T_WALL))

    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({
            "pieces": [{
                "name": PIECE_NAME,
                "verts": len(me.vertices),
                "tris": sum(len(p.vertices) - 2 for p in me.polygons),
                "size_x": round(size[0], 4),
                "size_y": round(size[1], 4),
                "size_z": round(size[2], 4),
                "base_z": round(min(zs), 4),
                "slots": len(me.materials),
                "faces_per_slot": {str(k): slots[k] for k in sorted(slots)},
                "fill_of": "Arch_Kit opening",
                "opening_w": OPENING_W,
                "opening_h": OPENING_H,
                "t_wall": T_WALL,
                "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
            }],
            "opening_w": OPENING_W,
            "opening_h": OPENING_H,
            "tile": TILE,
            "leg_w": LEG_W,
            "band_h": BAND_H,
            "h_total": H_TOTAL,
            "panel_t": PANEL_T,
            "rib_out": RIB_OUT,
            "rib_h": RIB_H,
            "n_ribs": N_RIBS,
            "frame_w": FRAME_W,
            "grid_source": "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts",
        }, fh, indent=2)

    bad = []
    if not width_ok:
        bad.append("width")
    if not height_ok:
        bad.append("height")
    if not base_ok:
        bad.append("base")
    if not centred_ok:
        bad.append("centred")
    if not two_sided:
        bad.append("slots")
    if size[1] > T_WALL:
        bad.append("depth")

    print("GARAGE_VIOLATIONS=%s" % (",".join(bad) if bad else "none"))
    print("GARAGE_OUT=" + out_dir)
    print("GARAGE_DONE")
    return bad


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\arch-garage"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    os.makedirs(out_dir, exist_ok=True)

    if bpy.app.background:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        build_all(bpy.context.scene, out_dir)
        return

    # LIVE GUI SESSION. A throwaway scene, then the artist's scene back exactly as it
    # was - never read_factory_settings here, which would DESTROY whatever is open.
    original = bpy.context.window.scene
    temp = bpy.data.scenes.new("ArchGarage_BUILD")
    bpy.context.window.scene = temp
    print("MCP_SAFE_MODE original_scene=%r temp_scene=%r" % (original.name, temp.name))
    try:
        build_all(temp, out_dir)
    finally:
        bpy.context.window.scene = original
        bpy.data.scenes.remove(temp)
        print("MCP_RESTORED scene=%r" % bpy.context.window.scene.name)


main()
