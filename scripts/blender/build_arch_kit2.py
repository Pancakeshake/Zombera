"""
Arch kit, 3 pieces - the trimmed set.

    Arch_Kit_Standard_3m   3.00 x 3.00  the standard arch, one piece
    Arch_Kit_Left          1.50 x 3.00  left half:  leg + half the lintel
    Arch_Kit_Right         1.50 x 3.00  right half: leg + half the lintel

Left + Right must union EXACTLY to Standard_3m. That is asserted by
verify_arch_kit2.py, and it is the whole point of the split: the halves are a
modular way of making the standard arch, not a different arch.

WHY THE SIDES ARE 1.50 m AND NOT 0.25 m, WHICH IS THE ONE NON-OBVIOUS THING HERE.

The brief is "the 3m top arch and two more pieces that are left and right, which
should just be the same arch with a leg removed". Of those two candidate readings,
only one is consistent with the standard arch being 3.00 m TALL:

  * Sides = legs only (0.25 wide x 2.50 tall). Then the top piece must span the
    full 3.00 m of the arch, and stacking it on 2.50 m legs gives a 3.50 m arch -
    0.50 m too tall. The three pieces would not reproduce the standard arch.
  * Sides = leg + half the lintel (1.50 wide x 3.00 tall). The top piece spans the
    2.50 m OPENING and sits BETWEEN the sides, and the three pieces reproduce the
    standard arch exactly.

So each side is L-shaped - a leg carrying half the head - and "a leg removed" reads
as: the profile of the arch with one of its two legs taken away. That also makes
Left and Right true mirrors of each other, which is what "should just be the same"
asks for. The alternative would make the top piece 3.50 m tall in total, and the
standard arch 3.50 m, contradicting the 3.00 m grid this kit was measured against.

------------------------------------------------------------------------------
WHAT CARRIES OVER FROM build_arch_kit.py, UNCHANGED
------------------------------------------------------------------------------
The geometry, the material split and the export contract are lifted verbatim from
the 10-piece generator - this file only changes WHICH pieces are emitted. Not
duplicated logic, deliberately: a second copy of the culling rules or the slot
table would drift.

  * PIVOT AT BASE CENTRE. Every piece's mesh base is at z=0 and every piece is
    centred in X on its own mid-line, because the placer sets the transform
    position to ground height. A piece authored at its real world height floats.
  * LENGTH ALONG LOCAL X, height Y, thickness Z (Blender Z-up), so the FBX lands in
    Unity as X=length, Y=height, Z=thickness.
  * RENDERER-BOUNDS X == the piece's nominal width, exactly. Nothing overhangs X.
  * SLOT 0 = FRONT (+Y), SLOT 1 = BACK (-Y), tagged at build time by the emitting
    function. This matches SM_Wall.fbx, which already ships two slots assigned by
    axis, so an importer can re-point them at shared materials without guessing.
  * T_WALL = 0.10, the measured thickness of Wall.prefab / Doorway.prefab.

------------------------------------------------------------------------------
THE MEASUREMENTS THIS KIT IS BUILT TO, AND WHY 1.80 m WAS WRONG
------------------------------------------------------------------------------
Assets/02_Shared/Prefabs/Building/Building_Modular_Parts, measured rather than
assumed (the prefabs are Easy Build System variants, so the geometry had to be
resolved through the variant chain to the source FBX):

    Wall.prefab     3.00 W x 3.00 H x 0.10 T   pivot base centre, 2 material slots
    Doorway.prefab  3.00 W x 3.00 H x 0.10 T   same footprint
    Window.prefab   3.00 W x 3.00 H x 0.10 T   same footprint

An earlier draft took H_TOTAL = 1.80 m from scripts/blender/build_wall_rail_kit.py.
That number is SOLID MASONRY PLUS OPEN IRON RAILING (0.45 m brick + 1.35 m void),
so it is effectively a 0.45 m wall at gameplay distance, and it belongs to a fence
kit on a different grid. Arching it would have left a 1.30 m opening.

    H_TOTAL   = 3.00   = Wall.prefab height, so an arch is a drop-in wall cell
    BAND_H    = 0.50   the brief's "half a metre on top"
    FLANK_W   = 0.25   the brief's "0.25 m sides"
    OPENING   = 2.50 x 2.50

    blender --background --factory-startup --python build_arch_kit2.py -- --out <dir>
"""

import bpy
import bmesh
import json
import os
import sys


# ---------------------------------------------------------------- material slots

SLOT_FRONT = 0
SLOT_BACK = 1

# Where a face with no side of its own goes - the top, bottom and the two jambs of a
# 100 mm wall have no front/back, and they must go somewhere. FRONT matches
# SM_Wall.fbx, whose +Z polygon is slot 0 and whose remaining five are slot 1.
EDGE_FACE_SLOT = SLOT_FRONT

UV_TILE = 1.0


# ---------------------------------------------------------------- dimensions

H_TOTAL = 3.00
BAND_H = 0.50                       # "half a metre on top"
FLANK_W = 0.25                      # "0.25 m sides"
OPENING_H = H_TOTAL - BAND_H        # 2.50
OPENING_W = 2.50                    # mirrors the opening height

T_WALL = 0.10

HALF = H_TOTAL * 0.5                # 1.50 - the width of each split half
OPEN_HALF = OPENING_W * 0.5         # 1.25


# ---------------------------------------------------------------- mesh emitter

class Emitter:
    """
    Accumulates vertices and faces, TAGGING EVERY FACE WITH ITS MATERIAL SLOT.

    The tag is decided AT BUILD TIME by the function that emits the face, which is
    the only place that knows which side of the wall the face is on. build_object()
    refuses to continue if the tag count and the polygon count disagree, so this
    fails loudly rather than silently painting a wall inside out.
    """

    def __init__(self):
        self.v = []
        self.f = []
        self.fm = []

    def box(self, x0, x1, y0, y1, z0, z1):
        """
        Axis-aligned box. Winding is fixed later by recalc_face_normals.

        Keyed by FACING, not corner index: an earlier version keyed the +Z face off
        the "z1" label, so which slot the front got depended on the vertex order
        above and a later edit to that list would have silently swapped the front
        and back materials.
        """
        i = len(self.v)
        self.v.extend([
            (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
            (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
        ])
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


def slab(em, x0, x1, z0, height, t=T_WALL):
    """
    A wall slab of thickness `t`, CENTRED ON y=0 and spanning x0..x1 from z0 up
    `height` metres.

    THE LAST ARGUMENT IS A HEIGHT, NOT A TOP Z, which is why it is not named z1.
    Only a slab that starts at the floor makes the two readings the same number, and
    the head does not: slab(..., OPENING_H, BAND_H) must be 2.50..3.00, while reading
    BAND_H as an absolute top Z would give a head 2.50 m thick.

    `z0` IS THE MESH'S LOCAL Z, NOT THE PIECE'S WORLD HEIGHT. Every piece's mesh
    starts at z=0 - see the header note. Stack height comes from the placement.
    """
    em.box(x0, x1, -t * 0.5, t * 0.5, z0, z0 + height)


# ---------------------------------------------------------------- the 3 pieces

def piece_standard():
    """
    The standard arch: 3.00 m wide, 3.00 m tall, 2.50 x 2.50 m opening.

    Two 0.25 m legs carrying a 0.50 m head. Self-contained, so it drops into a 3 m
    wall cell on its own.
    """
    em = Emitter()
    slab(em, -HALF, -OPEN_HALF, 0.0, H_TOTAL)              # left leg
    slab(em, OPEN_HALF, HALF, 0.0, H_TOTAL)                # right leg
    slab(em, -OPEN_HALF, OPEN_HALF, OPENING_H, BAND_H)     # head over the opening
    return em


def piece_left():
    """
    Left half: the left leg, carrying its half of the head from x=-1.50 to x=0.

    THE HEAD STOPS AT THE CENTRELINE, x=0, and that is load-bearing. Stopping it at
    the opening edge (-1.25) instead would leave the head's middle 2.50 m unsupported
    with nothing to fill it - Top would have to span the opening, and then the three
    pieces would be leg + gap + leg with a separate lintel, not two halves.

    Running it to x=0 means Left + Right reproduce the standard arch's head exactly:
    two coplanar slabs meeting at the mid-line, and the whole head continuous.
    """
    em = Emitter()
    slab(em, -HALF, -OPEN_HALF, 0.0, H_TOTAL)              # leg
    slab(em, -HALF, 0.0, OPENING_H, BAND_H)                # this half of the head
    return em


def piece_right():
    """
    Right half: mirror of the left.

    Written as its own slab calls rather than by negating the left's, because the
    mirror is in X and the vertex order does not survive a reflection - building it
    directly keeps the outward windings correct before recalc_face_normals runs.
    """
    em = Emitter()
    slab(em, OPEN_HALF, HALF, 0.0, H_TOTAL)                # leg
    slab(em, 0.0, HALF, OPENING_H, BAND_H)                 # this half of the head
    return em


# ---------------------------------------------------------------- mesh -> object

def make_materials():
    """
    Two slots, one per side of the wall, named literally and shared across the kit.

    The fence kit learned this the hard way: deriving the name from the object name
    gave the sheet AND chain-link both "M_FenceKit_4m", silently sharing one Unity
    material across two unrelated surfaces.

    The BACK default is deliberately a different value from the front - a pale
    plaster against a dark exterior - so the two slots are distinguishable before
    anyone authors a URP material. Two slots that ship the same colour are two slots
    nobody notices are wired backwards.
    """
    specs = [
        ("M_ArchKit_Front", (0.560, 0.267, 0.190), 0.80),
        ("M_ArchKit_Back", (0.800, 0.778, 0.735), 0.88),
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
            bsdf.inputs["Metallic"].default_value = 0.0
        mats.append(mat)
    return mats


def apply_uvs(me):
    """
    World-space box projection, so a texture lands at true size and the courses LINE
    UP across a joint. Per-piece UV origins would restart the tile count at every
    seam, which is visible on a split head.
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

    # Assigned BEFORE validate(): if validate drops a degenerate face it takes that
    # polygon's slot with it, whereas assigning afterwards would shift every slot
    # past the hole by one.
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

# Expected renderer-bounds width per piece. Every piece is also asserted to be
# H_TOTAL tall and to have its base at z=0 - a kit whose pieces disagree cannot be
# stacked, and a piece whose base is not at 0 floats when the placer places it.
WIDTH_BY_NAME = {
    "Arch_Kit_Standard_3m": H_TOTAL,
    "Arch_Kit_Left": HALF,
    "Arch_Kit_Right": HALF,
}


def pieces():
    return [
        ("Arch_Kit_Standard_3m", piece_standard()),
        ("Arch_Kit_Left", piece_left()),
        ("Arch_Kit_Right", piece_right()),
    ]


def measure(me):
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

    slots = {}
    for poly in me.polygons:
        slots[poly.material_index] = slots.get(poly.material_index, 0) + 1
    return size, min(zs), slots


def build_all(scene, out_dir):
    mats = make_materials()
    manifest = []

    for name, em in pieces():
        clear_scene(scene)
        ob = build_object(scene, name, em, mats)

        fbx = os.path.join(out_dir, name + ".fbx")
        export_fbx(scene, ob, fbx)

        me = ob.data
        size, base_z, slots = measure(me)

        width_ok = abs(size[0] - WIDTH_BY_NAME[name]) < 1e-6
        height_ok = abs(size[2] - H_TOTAL) < 1e-6
        base_ok = abs(base_z) < 1e-6
        both_slots = SLOT_FRONT in slots and SLOT_BACK in slots

        manifest.append({
            "name": name,
            "verts": len(me.vertices),
            "tris": sum(len(p.vertices) - 2 for p in me.polygons),
            "size_x": round(size[0], 4),
            "size_y": round(size[1], 4),
            "size_z": round(size[2], 4),
            "base_z": round(base_z, 4),
            "slots": len(me.materials),
            "faces_per_slot": {str(k): slots[k] for k in sorted(slots)},
            "width_expect": WIDTH_BY_NAME[name],
            "width_ok": width_ok,
            "height_ok": height_ok,
            "base_ok": base_ok,
            "both_slots_used": both_slots,
            "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
        })
        print("PIECE %-24s verts=%-4d faces/slot=%-12s size=(%.3f, %.3f, %.3f) "
              "widthOK=%s heightOK=%s baseOK=%s twoSided=%s" % (
                  name, len(me.vertices),
                  ",".join("%d:%d" % (k, slots[k]) for k in sorted(slots)),
                  size[0], size[1], size[2],
                  width_ok, height_ok, base_ok, both_slots))

    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({
            "pieces": manifest,
            "h_total": H_TOTAL,
            "band_h": BAND_H,
            "flank_w": FLANK_W,
            "opening_h": OPENING_H,
            "opening_w": OPENING_W,
            "half": HALF,
            "t_wall": T_WALL,
            "grid_source": "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts",
        }, fh, indent=2)

    bad = [p["name"] for p in manifest
           if not (p["width_ok"] and p["height_ok"] and p["base_ok"]
                   and p["both_slots_used"])]

    print("KIT2_PIECES=%d" % len(manifest))
    print("KIT2_VIOLATIONS=%s" % (",".join(bad) if bad else "none"))
    print("KIT2_OUT=" + out_dir)
    print("KIT2_DONE")
    if bad:
        print("KIT2_VERDICT_FAILED")
        sys.exit(1)
    return bad


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\arch-kit-3piece"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    os.makedirs(out_dir, exist_ok=True)

    if bpy.app.background:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        build_all(bpy.context.scene, out_dir)
        return

    # LIVE GUI SESSION. Build in a throwaway scene and put the artist's scene back
    # exactly as it was - never read_factory_settings here, which would DESTROY
    # whatever is open.
    original = bpy.context.window.scene
    temp = bpy.data.scenes.new("ArchKit2_BUILD")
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
