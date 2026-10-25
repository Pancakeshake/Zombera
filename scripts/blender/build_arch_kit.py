"""
Modular arch / open-plan kit for the Building_Modular_Parts grid - headless Blender.

WHY A SCRIPT AND NOT BLENDER MCP: this kit is parametric (pitch, opening width,
band height, flank width). A script is re-runnable and diffable; a hand-sculpt is
not, and every tweak would be a manual edit nobody can reproduce. The blender-mcp
addon additionally CANNOT do this at all - its command queue is drained by a
Blender timer, so it does not run under --background. CLI only:

    blender --background --factory-startup --python build_arch_kit.py -- --out <dir>

------------------------------------------------------------------------------
WHY THE GRID IS 3.00 x 3.00 x 0.10, AND NOT THE FENCE KIT'S NUMBERS
------------------------------------------------------------------------------
This kit targets Assets/02_Shared/Prefabs/Building/Building_Modular_Parts, whose
pieces were measured (Blender FBX import, then Unity renderer bounds) rather than
assumed:

    Wall.prefab     3.00 W x 3.00 H x 0.10 T   pivot base centre, 2 material slots
    Doorway.prefab  3.00 W x 3.00 H x 0.10 T   same footprint
    Window.prefab   3.00 W x 3.00 H x 0.10 T   same footprint

So the module here is 3.00 m, and every arch piece is 3.00 m tall and 0.10 m thick
so it substitutes directly into a wall row.

TWO EARLIER NUMBERS WERE WRONG AND ARE RECORDED SO THEY ARE NOT RE-DERIVED:

  * 1.80 m. That is scripts/blender/build_wall_rail_kit.py H_TOTAL, and it counts
    SOLID MASONRY PLUS OPEN IRON RAILING (0.45 m brick + 1.35 m void), so it is
    effectively 0.45 m of wall at gameplay distance. Arching it would leave a
    1.30 m opening - a crawlspace. It is a fence kit, not a building kit, and it
    has nothing to do with this grid.
  * 2.50 m. A plausible-looking compromise derived from the 1.80 m fence figure
    before the Building_Modular_Parts wall was actually measured. Superseded by
    the measured 3.00 m.

WHAT THIS KIT DOES SHARE WITH THE FENCE KIT IS THE CONTRACT, not the scale:
pivot at base centre, length along local X, height Y, thickness Z, renderer-bounds
X == pitch exactly, one renderer per piece.

    H_TOTAL   = 3.00   = Wall.prefab height, so an arch is a drop-in wall cell
    BAND_H    = 0.50   the brief's "half a metre on top"
    FLANK_W   = 0.25   the brief's "0.25 m sides"
    OPENING   = 2.50 x 2.50

------------------------------------------------------------------------------
EVERY PIECE'S MESH BASE IS AT z=0, INCLUDING THE STACKING PIECES
------------------------------------------------------------------------------
The band pieces and the lintel belong at the TOP of a wall, but their meshes are
authored from z=0 like everything else, and the PLACEMENT supplies the height.

This is not tidiness - it is the bug this kit shipped once and the verifier caught.
The placer sets the transform position to ground height, so a band authored at its
real world height (z=2.50) is dropped on the ground and ends up 2.50 m in the air:

    PIVOT FAULT: base is at z=2.50000, not 0

The rule is uniform, which is what makes it checkable: mesh base always z=0,
stack height always supplied by the caller. A piece that breaks it is detected
rather than shipped, and `KIT_BASE_VIOLATIONS` below is that check.

The one piece that is deliberately NOT centred in X is the half band: it spans
-1.50..0.00 so that two of them reproduce the 3 m band exactly.

------------------------------------------------------------------------------
TWO MATERIAL SLOTS: FRONT FACE, BACK FACE
------------------------------------------------------------------------------
One mesh, two slots - slot 0 the +Z face, slot 1 the -Z face - so one side of a
wall can be painted differently from the other. Two slots rather than two objects
because a second object doubles the renderer count and z-fights when it sits flush.

THIS IS THE EXISTING CONVENTION, NOT A NEW ONE. SM_Wall.fbx already ships two
slots and assigns them by axis: its +Z polygon uses slot 0 and the other five use
slot 1. This kit keeps slot 0 = front, slot 1 = back, which is what lets an
importer re-point them at shared materials without guessing.

WHY THE TAG IS DECIDED AT BUILD TIME. The fence kit could find its second slot
with a geometric predicate (CHAIN_MESH_MAX_DEPTH) because chain-link had two
surfaces differing 2.5x in depth. That does not generalise: here the front and back
faces of a 100 mm wall are the SAME distance from centre and differ only in SIGN,
so a predicate would be a sign test that the normal-recalculation pass can flip.
The function that emits a face - the only place that actually knows which side it
is on - stores the slot index directly, and build_object() refuses to continue if
the tag count and polygon count disagree. It fails loudly rather than silently
painting a wall inside out.

A THIN WALL IS TWO-SIDED, not edge-split. A 100 mm wall has four narrow edge
faces (top, bottom, and the two jambs) that have no side of their own, and they
have to go somewhere: EDGE_FACE_SLOT sends them to the FRONT material, matching
SM_Wall, which gives slot 1 to those faces only because its front happens to be
slot 0. Flipping this constant flips every edge in the kit at once, which is the
point of it being a constant rather than four scattered decisions.

------------------------------------------------------------------------------
DUPLICATED GEOMETRY IS CULLED WHERE THE ARCH ALWAYS COVERS IT
------------------------------------------------------------------------------
An arch is always flanked by wall on both sides, so the faces where a side piece
butts the arch are never visible - and in a run they would sit exactly coplanar
with the arch's own jamb face and Z-FIGHT. The wall kit hit the same problem and
solved it by stopping a footing short of a pier (see its brick_base foot_x0). This
kit does it more directly: each piece declares which of its six box faces to emit.

That is why the culling lives in the piece builders rather than in the emitter -
only the piece knows what will be placed against it.

Run the preview sheet afterwards with preview_arch_kit.py, which renders by
RE-IMPORTING the FBX so the picture doubles as a round-trip test.
"""

import bpy
import bmesh
import json
import os
import sys


# ---------------------------------------------------------------- material slots

SLOT_FRONT = 0
SLOT_BACK = 1

# Where a face with no side of its own goes - see the header note. Matches SM_Wall,
# whose +Z polygon is slot 0 and whose remaining five are slot 1.
EDGE_FACE_SLOT = SLOT_FRONT

# Texture tile, in metres per UV unit. The kit ships no textures (the wall kit does
# not either), but a 1 m tile keeps a grid texture at true size if one is applied.
UV_TILE = 1.0


# ---------------------------------------------------------------- kit dimensions

# The brief, mapped onto the measured 3.00 m grid.
H_TOTAL = 3.00
BAND_H = 0.50                       # "half a metre on top"
FLANK_W = 0.25                      # "0.25 m sides"
OPENING_H = H_TOTAL - BAND_H        # 2.50
OPENING_W = 2.50                    # mirrors the opening height

T_WALL = 0.10                       # Wall.prefab / Doorway.prefab thickness

PITCH = 3.00                        # the module; every piece is exactly this wide

# Split positions along X, all derived from the two numbers the brief gave, so the
# kit cannot drift out of agreement with itself.
OPEN_HALF = OPENING_W * 0.5         # 1.25
HALF = PITCH * 0.5                  # 1.50

# Stacking heights for the run pieces. A WALL_PANEL is a full-height bay on its
# own; a FLANK panel is the same bay with the band course removed, so a BAND laid
# on top of it reaches H_TOTAL. Both are derived, never typed twice.
PANEL_H = H_TOTAL                   # 3.00
FLANK_PANEL_H = H_TOTAL - BAND_H    # 2.50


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

    def box(self, x0, x1, y0, y1, z0, z1, cull=()):
        """
        Axis-aligned box, with per-face side tagging and optional face culling.

        `cull` names faces to OMIT, by axis and direction: "x0","x1","y0","y1",
        "z0","z1". A run piece culls the ends it knows the arch covers - see the
        header note on culled geometry.

        one flat colour, which hides the feature the kit was asked for precisely

        Windings here are the OUTWARD ones for a box built in this corner order.
        They are not load-bearing (recalc_face_normals fixes them) but they are
        kept correct so the pre-recalc mesh is not inside-out, which matters
        because material_index is assigned before that pass and a face that later
        got flipped would still be tagged from this order.
        """
        i = len(self.v)
        self.v.extend([
            (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
            (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
        ])

        # Keyed by FACING, not by corner index. The naive version of this keyed the
        # +Z face off the "z1" label and which side that was depended on the vertex
        # order above - so a later edit to the vertex list would silently swap the
        # front and back materials. Naming the face by where it points removes that
        # coupling.
        #
        # EDGE_FACE_SLOT is where the four thin faces go. A 100 mm wall's reveal is
        # ONE colour rather than two, and that is a deliberate retreat: splitting
        # each edge face at the centreline was implemented and did not survive
        # mesh.validate(), which collapsed the split quads - the pieces came out
        # with 4 faces instead of 10 and BOTH slots still populated, i.e. it looked
        # like it worked while silently losing the edge faces entirely. A cosmetic
        # half-reveal is not worth geometry the validator can eat, so the reveals
        # keep the simpler treatment. If it is wanted later, the reliable way is to
        # emit each edge face as two boxes of half thickness rather than as split
        # quads, so validate() has nothing to collapse.
        faces = [
            ("z1", (2, 3, 7, 6), SLOT_FRONT),
            ("z0", (0, 1, 5, 4), SLOT_BACK),
            ("y0", (0, 3, 2, 1), EDGE_FACE_SLOT),
            ("y1", (4, 5, 6, 7), EDGE_FACE_SLOT),
            ("x0", (0, 4, 7, 3), EDGE_FACE_SLOT),
            ("x1", (1, 2, 6, 5), EDGE_FACE_SLOT),
        ]
        for key, quad, slot in faces:
            if key in cull:
                continue
            self.f.append(tuple(i + k for k in quad))
            self.fm.append(slot)


def slab(em, x0, x1, z0, height, t=T_WALL, cull=()):
    """
    A wall slab of thickness `t`, CENTRED ON y=0 and spanning x0..x1 from z0 up
    `height` metres.

    THE LAST ARGUMENT IS A HEIGHT, NOT A TOP Z, which is why it is not named z1.
    Only a slab that starts at the floor makes the two readings the same number, and
    the head does not: slab(..., OPENING_H, BAND_H) must be 2.50..3.00, while reading
    BAND_H as an absolute top Z would give a head 2.50 m thick.

    Centred on zero rather than on [0, t] because that is what Wall.prefab does
    (its mesh runs -0.05..+0.05), and because a piece that is symmetric about the
    wall plane can be rotated 180 degrees without moving off the grid line.

    `z0` IS THE MESH'S LOCAL Z, NOT THE PIECE'S WORLD HEIGHT, and every piece's
    mesh must start at z=0. See the header note on stack heights: the placer puts
    the transform at ground level, so a piece authored at its real world height
    floats in the air. Stack height is supplied by the placement, never baked into
    the mesh.

    """
    em.box(x0, x1, -t * 0.5, t * 0.5, z0, z0 + height, cull)


# ---------------------------------------------------------------- kit pieces

def piece_archway():
    """
    The one-piece archway: 3.00 m wide, 3.00 m tall, 2.50 x 2.50 m opening.

    A 0.25 m jamb each side carrying a 0.50 m band across the top - the brief, as
    a single drop-in wall cell. Self-contained: it carries its own jambs, so it is
    placed at a run's ends and between neighbours rather than butted to a copy of
    itself.
    """
    em = Emitter()
    slab(em, -HALF, -OPEN_HALF, 0.0, H_TOTAL)     # left jamb
    slab(em, OPEN_HALF, HALF, 0.0, H_TOTAL)       # right jamb
    slab(em, -OPEN_HALF, OPEN_HALF, OPENING_H, BAND_H)
    return em


def piece_archway_left():
    """
    Left jamb + the band directly over it. Full 3.00 m height.

    THE BAND STOPS AT THE OPENING EDGE on purpose. Extending it to x=0 would reach
    across the opening, and piece_archway_top() already spans that - so left+top+
    right would emit three coplanar band faces over the same span and z-fight along
    the whole lintel. Stopping at OPEN_HALF makes the three pieces tile edge to
    edge with nothing overlapping, and left+top+right then reproduce
    piece_archway() exactly rather than merely looking similar.

    Its x0 face is the run joint and is kept; a neighbour meets it there.
    """
    em = Emitter()
    slab(em, -HALF, -OPEN_HALF, 0.0, H_TOTAL)
    return em


def piece_archway_right():
    """Mirror of the left - derived from the same two constants, not re-typed."""
    em = Emitter()
    slab(em, OPEN_HALF, HALF, 0.0, H_TOTAL)
    return em


def piece_archway_top():
    """
    The lintel spanning the opening - the brief's "middle top of the archway".

    A STACKING PIECE: 2.50 x 0.50, authored with its mesh base at z=0 and moved to
    z=2.50 by the placement. Authoring it at its world height instead is the bug
    this kit already shipped once - the verifier reported "PIVOT FAULT: base is at
    z=2.50000", which is precisely the placer dropping it 2.50 m into the air.

    It sits ON the two jambs rather than overlapping them: it spans -1.25..1.25
    (the opening) and reaches past neither edge.
    """
    em = Emitter()
    slab(em, -OPEN_HALF, OPEN_HALF, 0.0, BAND_H)
    return em


def piece_arch_wall():
    """
    A full bay: arch in the middle, wall filling out to both pitch edges.

    This is the piece that proves the module composes - arch plus the two wall
    panels that close a 3.00 m cell - and it is built from the SAME slab calls as
    the loose pieces so it cannot drift out of agreement with them.
    """
    em = Emitter()
    slab(em, -HALF, -OPEN_HALF, 0.0, H_TOTAL)
    slab(em, OPEN_HALF, HALF, 0.0, H_TOTAL)
    slab(em, -OPEN_HALF, OPEN_HALF, OPENING_H, BAND_H)
    return em


def piece_wall_panel(w=HALF):
    """A plain full-height wall bay, centred. The "fill a run" piece."""
    em = Emitter()
    slab(em, -w, w, 0.0, PANEL_H)
    return em


def piece_flank_panel():
    """
    Full-height panel minus the band course, so a BAND lands on it at H_TOTAL.

    CULLED ON BOTH ENDS: a flank panel only ever exists between two arches, so both
    end faces are always covered. It is also the piece that would z-fight worst - a
    3 m panel between two 3 m arches runs its full length flush against both.
    """
    em = Emitter()
    slab(em, -HALF, HALF, 0.0, FLANK_PANEL_H, cull=("x0", "x1"))
    return em


def piece_band():
    """
    The band course as a repeating unit: 3.00 m long, 0.50 m deep.

    A STACKING PIECE - mesh base at z=0, moved to FLANK_PANEL_H by the placement.
    Full slab rather than a culled one because a band IS a capping course: unlike
    the flank panel it is meant to be seen from the end.
    """
    em = Emitter()
    slab(em, -HALF, HALF, 0.0, BAND_H)
    return em


def piece_band_half():
    """
    Half-length band, for closing a run that ends mid-module without cutting the
    3 m piece down by hand. Its x1 end is the run joint.

    NOT CENTRED, deliberately: it spans -1.50..0.00 so that butting two of them
    reproduces the 3 m band exactly, and so a half band caps a run's leading half
    without overhanging it.
    """
    em = Emitter()
    slab(em, -HALF, 0.0, 0.0, BAND_H)
    return em


def piece_infill():
    """
    Wall filling a whole 3.00 m bay with no opening - the piece for a stretch where
    nothing needs to pass through.
    """
    em = Emitter()
    slab(em, -HALF, HALF, 0.0, FLANK_PANEL_H, cull=("x0", "x1"))
    return em


# ---------------------------------------------------------------- mesh -> object

def make_materials():
    """
    Two slots, one per side of the wall, with names explicit rather than derived.

    The fence kit learned this the hard way: deriving the material name from the
    object name gave the paling "M_FenceKit_3m" and gave the sheet AND chain-link
    both "M_FenceKit_4m", silently sharing one Unity material across two unrelated
    surfaces. These names are literal and shared across the whole kit on purpose,
    so Unity imports one front material for every front face.

    The BACK default is deliberately a different value from the front - a pale
    plaster against a dark exterior - so the two slots are distinguishable in the
    viewport and in a render before anyone authors a URP material. Two slots that
    ship the same colour are two slots nobody notices are wired backwards.
    """
    specs = [
        ("M_ArchKit_Front", (0.470, 0.322, 0.235), 0.80),
        ("M_ArchKit_Back", (0.780, 0.755, 0.712), 0.88),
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
    World-space box projection at UV_TILE, so a texture lands at true size instead
    of being stretched to whatever the piece happens to measure.

    World-space (not per-face) is what makes a pattern LINE UP across a joint: the
    flank panel and the band are separate pieces at different heights, and a
    per-piece UV origin would restart the tile count at every seam. Both slots use
    the same projection - the two sides of a wall are the same wall.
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

# The renderer-bounds contract, asserted per piece. None = a piece whose X extent
# is NOT a run pitch, which is asserted as an expected width instead.
#
# THE TWO JAMBS ARE 0.250 m AND THAT IS CORRECT, not a fault. They are pieces of
# an archway, not modules: a 0.25 m jamb butts the arch and the wall run behind it.
# An earlier version of this table asserted PITCH for them and reported two
# "violations" that were the design working - which is exactly why the expected
# width is written down per piece rather than pattern-matched from the name.
PITCH_BY_NAME = {
    "Arch_Kit_Archway_3m": PITCH,
    "Arch_Kit_Archway_Left": FLANK_W,
    "Arch_Kit_Archway_Right": FLANK_W,
    "Arch_Kit_Archway_Top_2m5": OPENING_W,
    "Arch_Kit_ArchWall_3m": PITCH,
    "Arch_Kit_WallPanel_3m": PITCH,
    "Arch_Kit_FlankPanel_3m": PITCH,
    "Arch_Kit_Infill_3m": PITCH,
    "Arch_Kit_Band_3m": PITCH,
    "Arch_Kit_Band_Half_1m5": PITCH * 0.5,
}

# Every piece must be exactly this tall. A kit whose pieces disagree on height
# cannot be assembled, so it is asserted rather than eyeballed.
EXPECTED_H_BY_NAME = {
    "Arch_Kit_Archway_Top_2m5": BAND_H,
    "Arch_Kit_FlankPanel_3m": FLANK_PANEL_H,
    "Arch_Kit_Infill_3m": FLANK_PANEL_H,
    "Arch_Kit_Band_3m": BAND_H,
    "Arch_Kit_Band_Half_1m5": BAND_H,
}


def pieces():
    """(name, geometry) in kit order: archway family first, then run pieces."""
    return [
        # --- the brief, as one piece, and split into left / top / right ---
        ("Arch_Kit_Archway_3m", piece_archway()),
        ("Arch_Kit_Archway_Left", piece_archway_left()),
        ("Arch_Kit_Archway_Right", piece_archway_right()),
        ("Arch_Kit_Archway_Top_2m5", piece_archway_top()),
        # --- run pieces that extend an arcade sideways ---
        ("Arch_Kit_ArchWall_3m", piece_arch_wall()),
        ("Arch_Kit_WallPanel_3m", piece_wall_panel()),
        ("Arch_Kit_FlankPanel_3m", piece_flank_panel()),
        ("Arch_Kit_Infill_3m", piece_infill()),
        ("Arch_Kit_Band_3m", piece_band()),
        ("Arch_Kit_Band_Half_1m5", piece_band_half()),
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

        expected_pitch = PITCH_BY_NAME.get(name)
        expected_h = EXPECTED_H_BY_NAME.get(name, H_TOTAL)
        pitch_ok = expected_pitch is None or abs(size[0] - expected_pitch) < 1e-6
        height_ok = abs(size[2] - expected_h) < 1e-6
        # The placer sets the transform to ground height, so a mesh whose base is
        # not z=0 is placed at the wrong height. See the header note - this is the
        # check that caught the stacking pieces authored at their world height.
        base_ok = abs(base_z) < 1e-6
        # Both slots must be USED - a piece that silently lost its back tag would
        # ship painted one colour on both sides and look fine in a lineup.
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
            "pitch_expect": expected_pitch,
            "height_expect": expected_h,
            "pitch_ok": pitch_ok,
            "height_ok": height_ok,
            "base_ok": base_ok,
            "both_slots_used": both_slots,
            "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
        })
        print("PIECE %-28s verts=%-4d faces/slot=%-12s size=(%.3f, %.3f, %.3f) "
              "pitchOK=%s heightOK=%s baseOK=%s twoSided=%s" % (
                  name, len(me.vertices),
                  ",".join("%d:%d" % (k, slots[k]) for k in sorted(slots)),
                  size[0], size[1], size[2],
                  pitch_ok, height_ok, base_ok, both_slots))

    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({
            "pieces": manifest,
            "h_total": H_TOTAL,
            "band_h": BAND_H,
            "flank_w": FLANK_W,
            "opening_h": OPENING_H,
            "opening_w": OPENING_W,
            "pitch": PITCH,
            "t_wall": T_WALL,
            "flank_panel_h": FLANK_PANEL_H,
            "grid_source": "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts",
        }, fh, indent=2)

    bad_pitch = [p["name"] for p in manifest if not p["pitch_ok"]]
    bad_h = [p["name"] for p in manifest if not p["height_ok"]]
    bad_base = [p["name"] for p in manifest if not p["base_ok"]]
    one_sided = [p["name"] for p in manifest if not p["both_slots_used"]]

    print("KIT_PIECES=%d" % len(manifest))
    print("KIT_PITCH_VIOLATIONS=%s" % (",".join(bad_pitch) if bad_pitch else "none"))
    print("KIT_HEIGHT_VIOLATIONS=%s" % (",".join(bad_h) if bad_h else "none"))
    print("KIT_BASE_VIOLATIONS=%s" % (",".join(bad_base) if bad_base else "none"))
    print("KIT_SINGLE_SIDED=%s" % (",".join(one_sided) if one_sided else "none"))
    print("KIT_OUT=" + out_dir)
    print("KIT_DONE")
    bad = bad_pitch + bad_h + bad_base + one_sided
    if bad:
        print("KIT_VERDICT_FAILED")
        sys.exit(1)
    return bad


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\arch-kit"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    os.makedirs(out_dir, exist_ok=True)

    if bpy.app.background:
        # Nothing to lose: a --factory-startup process owns its own file.
        bpy.ops.wm.read_factory_settings(use_empty=True)
        build_all(bpy.context.scene, out_dir)
        return

    # LIVE GUI SESSION. Build in a throwaway scene and put the artist's scene back
    # exactly as it was - never read_factory_settings here, which would DESTROY
    # whatever is open.
    original = bpy.context.window.scene
    temp = bpy.data.scenes.new("ArchKit_BUILD")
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
