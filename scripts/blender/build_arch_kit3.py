"""
Arch kit v3 - 3 m tile system, three pieces.

READ THIS FIRST, IT IS THE WHOLE SPEC. The arithmetic has exactly one solution that
reproduces the standard arch, and this is it:

    LEG_H = 2.50   the legs stop at 2.50, they do NOT run to 3.00
    BAND  = 0.50   the head occupies 2.50..3.00 across the full 3.00 m width

    Left  3.00 x 3.00   leg 0.00..0.25 (floor to 2.50) + head 0.00..1.50 at 2.50..3.00
    Right 3.00 x 3.00   leg 2.75..3.00 (floor to 2.50) + head 1.50..3.00 at 2.50..3.00
    Top   3.00 x 0.50   a solid band at 2.50..3.00, NO opening in it

WHY THE LEGS STOP AT 2.50 AND NOT 3.00. This is the correction that mattered. If the
legs ran the full 3.00 m, a 3.00 m top band would have nowhere to go except above
them, making the arch 3.50 m tall. Stopping the legs at 2.50 puts the whole 0.50 m
head inside the 3.00 m tile, and the three pieces then reproduce the standard arch
exactly:

    Left + Right            -> the standard arch (asserted, see verify_arch_kit3.py)
    Left + Top + Right      -> one 3.00 x 3.00 tile, head and all

Each half carries HALF THE HEAD, from its outer edge to x=1.50, so the two heads
meet at the middle of the tile. That is what lets a half also be a stand-alone end
piece: its head reaches inward to the tile centre whether or not a Top follows it.

A 9.00 m RUN IS THREE TILES:

    x 0.00..3.00   Left    an arch end
    x 3.00..6.00   Middle  a solid 3.00 x 3.00 wall panel, NO opening
    x 6.00..9.00   Right   the mirrored arch end

which is why the kit also needs a plain panel - Middle_3m - for the bays between
arches. Left/Right/Top alone can only build a run where EVERY bay is an arch.

------------------------------------------------------------------------------
UNCHANGED FROM build_arch_kit2.py
------------------------------------------------------------------------------
Geometry primitives, the two-slot split, the export contract and the grid
measurements are lifted verbatim; this file changes WHICH pieces are emitted and
where the head sits. Not duplicated logic on purpose - a second copy of the culling
rules or the slot table would drift.

  * PIVOT AT BASE CENTRE, mesh base at z=0, centred in X on its own mid-line. The
    placer sets the transform to ground height, so a piece authored at its world
    height floats.
  * LENGTH ALONG LOCAL X, height Y, thickness Z (Blender Z-up), so the FBX lands in
    Unity as X=length, Y=height, Z=thickness.
  * SLOT 0 = FRONT (+Y), SLOT 1 = BACK (-Y), tagged at build time by the emitting
    function. Matches SM_Wall.fbx, which already ships two slots assigned by axis.
  * T_WALL = 0.10, the measured thickness of Wall.prefab / Doorway.prefab.

The grid, measured rather than assumed (the prefabs are Easy Build System variants,
so the geometry had to be resolved through the variant chain to the source FBX):

    Wall.prefab / Doorway.prefab / Window.prefab   3.00 W x 3.00 H x 0.10 T

An earlier draft took H_TOTAL = 1.80 m from build_wall_rail_kit.py. That is SOLID
MASONRY PLUS OPEN IRON RAILING (0.45 m brick + 1.35 m void) on a different grid
entirely, and arching it would have left a 1.30 m opening.

    blender --background --factory-startup --python build_arch_kit3.py -- --out <dir>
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
TILE = 3.00                         # the run module
BAND_H = 0.50                       # "half a metre on top"
LEG_W = 0.25                        # "0.25 m sides"
LEG_H = H_TOTAL - BAND_H            # 2.50 - the legs STOP here, see the header
OPENING_H = LEG_H                   # 2.50
OPENING_W = TILE - LEG_W * 2        # 2.50

T_WALL = 0.10

HALF = TILE * 0.5                   # 1.50 - where the two half-heads meet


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
    A wall slab of thickness `t`, CENTRED ON y=0, spanning x0..x1 from z0 upward
    `height` metres.

    THE LAST ARGUMENT IS A HEIGHT, NOT A TOP Z. This is a live trap: build_arch_kit2
    gave every piece a base of 0, so "z0=" and "height=" were the same number and the
    two meanings were indistinguishable. They stop being the same the moment a piece
    has a slab that does not start at the floor - the head does - and passing an
    absolute top Z then silently produces a head 2.50 m thick instead of 0.50 m.
    The parameter is named for what it is for that reason.
    """
    em.box(x0, x1, -t * 0.5, t * 0.5, z0, z0 + height)


# ---------------------------------------------------------------- the pieces

def piece_left():
    """
    Left tile of a run: a FULL 3.00 x 3.00 piece.

    A leg on the OUTER edge (x 0.00..0.25) running floor to LEG_H, plus the head
    across the WHOLE tile width (x 0.00..3.00) at LEG_H..H_TOTAL.

    THE HEAD SPANS THE FULL 3.00 m, WHICH IS THE POINT OF THE PIECE. An earlier
    version had each half carry only its own 1.50 m of head, which made Left+Right a
    pair that could only be placed together. A full-width head makes Left a COMPLETE
    arch tile on its own - an end piece - which is what "the two L pieces should be
    full 3m length" asks for. Left and Right are then mirror images, each a valid
    3.00 m tile by itself, and a run needs a plain Middle between them.

    The mesh runs 0.00..3.00 rather than being centred on the origin: this is a run
    piece that always sits at a tile's left edge, so an origin there is the useful
    one for laying out a run. Verify scripts transform by DELTA, not by absolute
    position, so a non-centred mesh is safe.
    """
    em = Emitter()
    slab(em, 0.0, LEG_W, 0.0, LEG_H)            # outer leg, floor to LEG_H
    slab(em, 0.0, TILE, LEG_H, BAND_H)          # head across the whole tile
    return em


def piece_right():
    """
    Right tile of a run: mirror of Left - leg on the OUTER edge at x 2.75..3.00,
    head across the whole tile.

    Written as its own slab calls rather than by reflecting the left's, because the
    mirror is in X and vertex order does not survive a reflection - building it
    directly keeps the outward windings correct before recalc_face_normals runs.
    """
    em = Emitter()
    slab(em, TILE - LEG_W, TILE, 0.0, LEG_H)    # outer leg
    slab(em, 0.0, TILE, LEG_H, BAND_H)          # head across the whole tile
    return em


def piece_top():
    """
    The 3.00 m top piece: a solid band, x 0.00..3.00, 0.50 m deep.

    NO OPENING IN IT - it reads as an inverted U's top rail and is not one. Its job
    in a run is to CAP a plain bay: Top_3m laid at z=2.50 brings a 2.50 m bay up to
    the full 3.00 m so its top lines up with the arch tiles either side. It is also
    the spare capping course for any wall the kit did not build.

    IT LIVES AT z=0 LIKE EVERY OTHER PIECE, and the placement moves it to 2.50.
    Authoring it at its world height instead is a bug this kit already shipped once:
    the placer sets the transform to ground height, so a mesh starting at 2.50 is
    dropped on the ground and ends up 2.50 m in the air. A mesh base of 0 is also
    what makes `base_ok` checkable for every piece by the same rule.
    """
    em = Emitter()
    slab(em, 0.0, TILE, 0.0, BAND_H)
    return em


def piece_middle():
    """
    The piece that bridges two L arms: a 3.00 m x 0.50 m band, NO legs.

    IT IS THE HEAD BAND AND NOTHING ELSE. An earlier version was a full-height
    3.00 x 3.00 solid, which is wrong in a way only the assembled run shows: the L
    pieces already reach up to LEG_H across their whole width, so a full-height
    middle simply WALLS UP the bay between two arches. What is actually missing
    between two L ends is only the head - the bit that travels toward its neighbour
    at 2.50..3.00 - so this piece is exactly that, and nothing below it.

    So the 9.00 m run is Left + Middle + Right with the middle bay OPEN: two arch
    openings and a continuous head across all three tiles.

    IT LIVES AT z=0 LIKE EVERY OTHER PIECE, and the placement puts it at 2.50. That
    keeps `base_ok` a uniform rule for the whole kit, and keeps the one bug this kit
    already shipped once from coming back: a mesh authored at its world height is
    dropped on the ground by the placer and ends up floating.
    """
    em = Emitter()
    slab(em, 0.0, TILE, 0.0, BAND_H)
    return em


def piece_standard():
    """
    The standard arch as ONE piece: 3.00 x 3.00, 2.50 x 2.50 opening.

    Kept because it is the drop-in wall cell - one object where Left + Right would
    be two, for anywhere the split is not needed.
    """
    em = Emitter()
    slab(em, 0.0, LEG_W, 0.0, LEG_H)                    # left leg
    slab(em, TILE - LEG_W, TILE, 0.0, LEG_H)            # right leg
    slab(em, 0.0, TILE, LEG_H, BAND_H)                  # head, full width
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

# Expected renderer-bounds width and height per piece. A kit whose pieces disagree on
# either cannot be stacked, and a piece whose base is not at z=0 floats when placed.
EXPECT_BY_NAME = {
    "Arch_Kit_Left":      (TILE, H_TOTAL),
    "Arch_Kit_Right":     (TILE, H_TOTAL),
    "Arch_Kit_Top_3m":    (TILE, BAND_H),
    # The bridging band: full tile width, but only the head's height, because below
    # it is the open bay between two arches.
    "Arch_Kit_Middle": (TILE, BAND_H),
    "Arch_Kit_Standard_3m": (TILE, H_TOTAL),
}


def pieces():
    return [
        ("Arch_Kit_Left", piece_left()),
        ("Arch_Kit_Right", piece_right()),
        ("Arch_Kit_Top_3m", piece_top()),
        ("Arch_Kit_Middle", piece_middle()),
        ("Arch_Kit_Standard_3m", piece_standard()),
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
        want_w, want_h = EXPECT_BY_NAME[name]

        width_ok = abs(size[0] - want_w) < 1e-6
        height_ok = abs(size[2] - want_h) < 1e-6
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
            "width_expect": want_w,
            "height_expect": want_h,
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
            "tile": TILE,
            "band_h": BAND_H,
            "leg_w": LEG_W,
            "leg_h": LEG_H,
            "opening_h": OPENING_H,
            "opening_w": OPENING_W,
            "half": HALF,
            "t_wall": T_WALL,
            "grid_source": "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts",
            "run_9m": ["Arch_Kit_Left", "Arch_Kit_Middle", "Arch_Kit_Right"],
        }, fh, indent=2)

    bad = [p["name"] for p in manifest
           if not (p["width_ok"] and p["height_ok"] and p["base_ok"]
                   and p["both_slots_used"])]

    print("KIT3_PIECES=%d" % len(manifest))
    print("KIT3_VIOLATIONS=%s" % (",".join(bad) if bad else "none"))
    print("KIT3_OUT=" + out_dir)
    print("KIT3_DONE")
    if bad:
        print("KIT3_VERDICT_FAILED")
        sys.exit(1)
    return bad


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\arch-kit-3m"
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
    temp = bpy.data.scenes.new("ArchKit3_BUILD")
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
