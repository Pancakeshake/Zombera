"""
Barbed-wire chain-link variant of the existing modular fence kit - headless Blender.

WHY A SEPARATE SCRIPT AND A SEPARATE OUTPUT DIRECTORY: the brief was "add barbed
wire ... keeping sizing the same". Editing build_fence_kit.py in place would have
re-exported all seven existing FBX files, so any accidental change to a shared
helper would silently move pieces that 51,435 world renderers already reference.
This script writes to its OWN directory (fence-kit-barbed) and emits ONLY the new
pieces, so the existing kit is untouched by construction rather than by care.

CONTRACT THIS OUTPUT MUST SATISFY (lifted verbatim from build_fence_kit.py, which
took it from CityPrefabResidentialLotBuilder.Fences.cs):

  * PIVOT AT BASE CENTRE - z=0 is the foot of the fence.
  * LENGTH ALONG LOCAL X, height Y, thickness Z in Blender's Z-up frame, so the
    FBX lands in Unity as X=length, Y=height, Z=thickness. The placer applies
    LookRotation(dir, up) * Euler(0, 90, 0), mapping local +X onto the run.
  * PITCH IS MEASURED FROM SnapSocket_Left/Right, which FenceKitImporter writes
    from an EXPLICIT number. Renderer-bounds X is only the fallback used when
    sockets are absent, which is why the arms below are allowed to overhang X -
    see BARB_OVERHANG_X. Bounds on this piece are 4.124 m against a 4.000 m pitch,
    and that is intentional and safe.
  * ONE RENDERER PER PIECE - post, rails, arms and wire are welded into the panel.

WHAT "KEEPING SIZING THE SAME" MEANS, CONCRETELY - the distinction this file is
built around:

    The RUN MODULE STRIDE is unchanged. Pitch is still 4.0 m, exactly the
    existing chain-link panel's, so a barbed panel and a plain one interleave in
    one run with no seam and no re-spacing. Footprint, thickness and post width
    are unchanged too.

    The HEIGHT is necessarily taller. Barbed wire that does not project above the
    fence top is not barbed wire. Bolting it onto a 1.85 m post would have put the
    arms at eye level, so the post grows to 2.50 m - which is the real-world
    number for a chain-link security fence (2.4 m fabric + 0.1 m rail + barbed
    topping) and reads correctly against the kit's 1.85 m domestic pieces.

  So this is a VARIANT, not an edit: Fence_Panel_Chainlink_4m is still 4.0 x 1.85
  and Fence_Post_Steel is still 1.85. A run stays pure or mixes deliberately.

THE ARM ANGLE IS 60 DEGREES FROM HORIZONTAL, not 45. Real barbed topping is
60-75 degrees; a 45 degree V reads as a decorative croquet hoop. At 60 degrees
over a 0.30 m arm the tip rises 0.26 m and projects only 0.15 m per side, so the
overhang stays small enough to be invisible in the run while the V still
silhouettes from the side.

THE BARBS FACE ALONG THE RUN (+X). This is the one geometric decision that
matters for how the piece reads, and it is not the obvious one. The wire runs
across Z, i.e. ALONG the run, because the arms splay in X and the wire always
spans the gap between two tips. That puts the wire and its barbs edge-on to a
player walking past the fence - which is the view barbed wire is actually seen
from, and the view in which a barb has to read. Splaying the arms in Z instead
would have run the wire straight through the fence and turned every barb into a
dot.

TWO OUTPUT DIRECTORIES, BECAUSE THE SANDBOX FORBIDS ONE OF THEM. `--out` is where
the FBX are written and must be somewhere the Blender PROCESS may create files;
`--publish` is where the kit is expected to live and is written by COPYING, which
is a job for whomever can write there. Under a DSH sandbox those are different
places - Blender is denied creating a file in the workspace while the harness is
not - so the split is explicit rather than assumed. Pass no --publish and the two
collapse into the old single-directory behaviour.

Run:
  blender --background --factory-startup --python build_fence_barbed_kit.py -- \
      --out <writable-dir> [--publish <kit-dir>]
"""

import bpy
import bmesh
import json
import math
import os
import shutil
import sys


# ---------------------------------------------------------------- mesh helpers
#
# Copied from build_fence_kit.py rather than imported. These scripts run under
# `blender --python <file>`, so there is no package beside them to import from,
# and the wall-rail kit already made the same call. Duplication is the cheap
# option here: a shared module is one more thing that can be out of sync, and
# these five functions have not changed since the kit was authored.

def add_box(v, f, x0, x1, y0, y1, z0, z1):
    """Axis-aligned box. Winding is fixed later by recalc_face_normals."""
    i = len(v)
    v.extend([
        (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
        (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1),
    ])
    f.extend([
        (i + 0, i + 3, i + 2, i + 1),
        (i + 4, i + 5, i + 6, i + 7),
        (i + 0, i + 1, i + 5, i + 4),
        (i + 2, i + 3, i + 7, i + 6),
        (i + 3, i + 0, i + 4, i + 7),
        (i + 1, i + 2, i + 6, i + 5),
    ])


def build_object(name, verts, faces, tile=1.0):
    """One mesh object, normals recalculated, world-space box-projected UVs."""
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.validate(verbose=False)
    me.update()

    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()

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
            uv.data[li].uv = (u / tile, w / tile)

    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def assign_material(ob, name, colour):
    """A named slot with a base colour, so Unity import groups surfaces sanely
    and a human can see the intent before URP materials are authored."""
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = colour + (1.0,)
    ob.data.materials.append(mat)


# ---------------------------------------------------------------- dimensions
#
# Every number here is either INHERITED from build_fence_kit.py or DERIVED from an
# inherited number. Nothing is typed twice, so the variant cannot drift away from
# the kit it belongs to.

PITCH = 4.0            # unchanged: the existing chain-link panel's pitch
POST_W = 0.075         # unchanged: 75 mm post, between the kit's 100 mm and 65 mm
POST_H = 2.50          # TALLER than the kit's 1.85 - see the module note above
RAIL_R = 0.018         # unchanged
CAP_H = 0.020          # unchanged
CAP_OVER = 0.010       # unchanged
MESH_T = 0.002         # unchanged: the chain-link infill plane's half-thickness

# The chain-link fabric and its rails sit exactly where they do on the 1.85 m
# panel, MEASURED FROM THE TOP DOWN rather than from the ground up. Deriving it
# downwards is what keeps the two panels' wire, rails and fabric at the same
# heights if either the post or the fabric height is ever revisited.
H_FABRIC = 1.80        # unchanged: top of the fabric / top rail

# Barbed topping. 0.30 m arm at 60 degrees from horizontal.
ARM_LEN = 0.300
ARM_ANGLE_DEG = 60.0
ARM_BOX = 0.026        # arm section; slim enough to read as rod, thick enough to silhouette

# WIRE AND BARB SIZES ARE SET BY LEGIBILITY, NOT BY THE REAL ARTICLE, and two
# renders are what settled them. A real strand is 1.6 mm radius and a real barb spur
# about 15 mm long. Modelled honestly and rendered from the front, the WIRE came out
# at ~2 px on the 4 m sheet and vanished, and the barbs came out as featureless
# specks - the topping read as a bare V with grit on it.
#
# WIRE_R = 0.0045: a 9 mm strand, against 3.2 mm for the real article. That is 2.8x
# real gauge and it is a deliberate compromise, but it is the SMALLER of the two
# values tried - the first was 9.5 mm radius (19 mm strand, 6x real) and it read as a
# smooth steel bar rather than wire. 9 mm still holds a line at gameplay distance
# while sitting at half the thickness of the 18 mm top rail beside it, which is the
# proportion that makes it read as wire. Wire is also drawn as a chain of straight
# boxes, so an over-thick one looks milled; a thin one hides the segmentation.
#
# If it still reads heavy, 0.0035 (7 mm) is the next step down and is still ~10 px on
# the close-up. Below about 0.003 the strand stops resolving on the 4 m sheet at all,
# which is the failure the original honest 1.6 mm produced.
WIRE_R = 0.0045

# LENGTH AND THICKNESS ARE SEPARATE NUMBERS, and the first attempt at making the
# barbs read conflated them into one - 24 mm of both - which produced a 48 mm cube
# on each barb that swallowed the strand it was supposed to sit on. A barb has to be
# LONG and THIN: enough reach to cross the strand by a clear margin and read as a
# cross, on a rod thin enough that the wire still shows through it.
BARB_REACH = 0.030
BARB_ROD_R = 0.0035

# How long each box in the wire chain is along the run. Smaller is smoother and
# heavier; 39 mm keeps a 4 m strand to 104 boxes per line and still reads as straight.
WIRE_SEGMENT = 0.039

# THREE STRANDS, NOT TWO. Two read as a single thick line from any distance because
# their 20 mm separation is under the strand's own apparent width once mipped. Three
# at 40 mm give a clear ladder, which is also closer to a real multi-strand barbed
# topping. The list is the source of truth: the strands, the barbs and the panel's
# depth all derive from it, so a fourth line is one entry here and nothing else.
STRAND_OFFSETS_Y = (-0.020, 0.0, 0.020)

# Derived, never typed:
ARM_RUN = ARM_LEN * math.cos(math.radians(ARM_ANGLE_DEG))   # 0.150 horizontal
ARM_RISE = ARM_LEN * math.sin(math.radians(ARM_ANGLE_DEG))  # 0.260 vertical

SLOT_ARM_BASE = POST_H - CAP_H          # 2.480 - the arms spring from under the cap
WIRE_Z = SLOT_ARM_BASE + ARM_RISE * 0.5  # 2.610 - the two wire strands
BARB_OVERHANG_X = ARM_RUN + ARM_BOX * 0.5  # 0.163 per side


# ---------------------------------------------------------------- barbed parts

def add_arm(v, f, x_base, z_base, direction):
    """
    One sloping arm, as a rotated rectangular prism through explicit corners.

    Built the same way add_brace() in build_fence_kit.py builds a diagonal: eight
    explicit corners. A stack of axis-aligned boxes to approximate a 60 degree rod
    reads as a staircase, which is what the original kit's first preview showed
    and why add_brace exists at all.
    """
    dx = math.cos(math.radians(ARM_ANGLE_DEG)) * direction
    dz = math.sin(math.radians(ARM_ANGLE_DEG))
    # Perpendicular in the XZ plane, so the arm has a square section.
    px, pz = -dz * ARM_BOX * 0.5, dx * ARM_BOX * 0.5
    half_y = ARM_BOX * 0.5

    tip_x = x_base + dx * ARM_LEN
    tip_z = z_base + dz * ARM_LEN

    corners = [
        (x_base + px, z_base + pz),
        (tip_x + px, tip_z + pz),
        (tip_x - px, tip_z - pz),
        (x_base - px, z_base - pz),
    ]

    i = len(v)
    for cx, cz in corners:
        v.append((cx, -half_y, cz))
    for cx, cz in corners:
        v.append((cx, half_y, cz))

    f.append((i + 0, i + 1, i + 2, i + 3))
    f.append((i + 7, i + 6, i + 5, i + 4))
    for k in range(4):
        a, b = k, (k + 1) % 4
        f.append((i + a, i + 4 + a, i + 4 + b, i + b))


def add_wire_run(v, f, z, y, r):
    """
    One strand ACROSS THE FULL PITCH, built as a chain of boxes along X.

    THIS WAS WRONG FOR FOUR RENDERS AND THE PREVIEWS COULD NOT SHOW IT. The first
    version emitted a single add_box(-r, r, ...), which is a 19 mm stub at the origin -
    not a strand. It measured correctly on the panel's overall bounds and produced no
    error, so every check that looked at the piece as a whole passed; the topping just
    never had any wire in it, and each render was explained away as a lighting or
    thickness problem. The dump that finally caught it read:

        AT_WIRE_HEIGHT n=656 x=[-1.8860, 1.7260]

    - 656 vertices at the wire height, none of them beyond the barbs, because the only
    wire geometry was one stub next to the post.

    The number of boxes is per-unit-length rather than a fixed count, so the strand
    stays continuous if PITCH ever changes.
    """
    half = PITCH * 0.5 + 0.001
    segments = max(1, int(round((half * 2.0) / WIRE_SEGMENT)))
    step = (half * 2.0) / segments
    for i in range(segments):
        x0 = -half + i * step
        add_box(v, f, x0, x0 + step, y - r, y + r, z - r, z + r)


def add_barb(v, f, cx, cy, cz):
    """
    Four spurs in the classic barbed-wire cross, at 90 degree steps, as thin rods
    splayed in the YZ plane - the plane perpendicular to the strand. Each spur runs
    from the strand axis (cy, cz) outward to BARB_REACH, so it crosses the strand.

    THE PLANE IS YZ BECAUSE THE STRAND RUNS ALONG X, and getting that wrong is easy
    and was got wrong once here. The arms splay in X, so the wire spans X, so the
    perpendicular - the true barbed-wire cross - is YZ. That plane also happens to be
    face-on to a viewer standing in front of the fence, which is why the classic
    cross reads at all.

    Splaying in XZ instead - which an earlier revision did, on the mistaken reasoning
    that YZ is "edge-on to the camera" - points two of the four spurs ALONG the wire,
    where they merge with the strand and disappear, leaving a barb that reads as a
    plain vertical tick. Both revisions render; only this one produces a cross.
    """
    for k in range(4):
        ang = math.radians(90.0 * k)
        uy, uz = math.cos(ang), math.sin(ang)
        # FROM THE STRAND AXIS OUT TO BARB_REACH, not a 7 mm cube centred at BARB_REACH: a cube whose
        # centre is 30 mm out leaves a 22 mm air gap to the 4.5 mm strand, which is 192 detached cubes.
        y0, y1 = sorted((cy, cy + uy * BARB_REACH))
        z0, z1 = sorted((cz, cz + uz * BARB_REACH))
        add_box(v, f,
                cx - BARB_ROD_R, cx + BARB_ROD_R,
                y0 - BARB_ROD_R, y1 + BARB_ROD_R,
                z0 - BARB_ROD_R, z1 + BARB_ROD_R)


def panel_chainlink_barbed(pitch=PITCH, fence_h=H_FABRIC, post_h=POST_H):
    """
    Chain-link panel with a 60 degree barbed-wire topping: capped post, top and
    bottom rail, the thin alpha-cutout fabric plane, two sloping arms and two
    barbed strands across the pitch.

    The fabric and rail block is the existing panel's geometry verbatim - same
    post_x0, same rail section, same fabric plane - so the two pieces line up if
    they are ever placed in the same run.
    """
    v, f = [], []
    half = pitch * 0.5
    post_x0 = -half

    # --- post, cap and arms (slot 0) ---------------------------------------
    add_box(v, f, post_x0, post_x0 + POST_W, -POST_W * 0.5, POST_W * 0.5,
            0.0, post_h - CAP_H)
    # The cap overhangs in +X and in depth only: overhanging in -X would be fine
    # here because the pitch comes from the sockets, but keeping the same rule as
    # the existing kit means the two posts cannot disagree at a joint.
    add_box(v, f, post_x0, post_x0 + POST_W + CAP_OVER,
            -(POST_W * 0.5 + CAP_OVER), POST_W * 0.5 + CAP_OVER,
            post_h - CAP_H, post_h)

    # Both arms spring from the post's centre. Splaying them from the post centre
    # rather than from its edges keeps the V's balance on the post, which is what
    # makes the topping read as mounted rather than as fallen onto.
    post_cx = post_x0 + POST_W * 0.5
    add_arm(v, f, post_cx, SLOT_ARM_BASE, +1.0)
    add_arm(v, f, post_cx, SLOT_ARM_BASE, -1.0)

    # --- rails and fabric (rails slot 0, fabric slot 1) --------------------
    add_box(v, f, post_x0, half, -RAIL_R, RAIL_R, fence_h - RAIL_R * 2, fence_h)
    add_box(v, f, post_x0, half, -RAIL_R, RAIL_R, 0.0, RAIL_R * 2)

    add_box(v, f, post_x0 + POST_W, half - RAIL_R, -MESH_T, MESH_T,
            RAIL_R * 2, fence_h - RAIL_R * 2)

    # --- barbed wire (slot 0 - bare galvanised, no fabric texture) ---------
    # Every strand, then a barb at every station on every strand. Both loops read
    # STRAND_OFFSETS_Y, so the count is never restated and cannot drift out of step.
    for sy in STRAND_OFFSETS_Y:
        add_wire_run(v, f, WIRE_Z, sy, WIRE_R)

    # Barbs at a 0.24 m pitch along the run, starting and ending half a spacing inside
    # the panel so no barb lands exactly on a joint where two panels' barbs would
    # collide. 0.24 rather than the 0.20 a real roll is spaced at, so that with 30 mm
    # spurs the barbs stay distinct instead of merging into a continuous fuzzy line.
    barb_pitch = 0.240
    count = int(pitch / barb_pitch)
    for i in range(count):
        bx = -half + barb_pitch * (i + 0.5)
        for sy in STRAND_OFFSETS_Y:
            add_barb(v, f, bx, sy, WIRE_Z)

    return v, f


def make_post(total_h=POST_H, w=POST_W, cap_h=CAP_H, cap_overhang=0.012):
    """
    Standalone steel post at the barbed variant's height - the run end post.

    Sized to `total_h` so it terminates a barbed run at exactly the same height as
    the panel's post. A 1.85 m Fence_Post_Steel at the end of a 2.50 m run reads
    as a missing piece, which is the failure the run end post exists to prevent.
    """
    v, f = [], []
    half = w * 0.5
    add_box(v, f, -half, half, -half, half, 0.0, total_h - cap_h)
    add_box(v, f, -half - cap_overhang, half + cap_overhang,
            -half - cap_overhang, half + cap_overhang,
            total_h - cap_h, total_h)
    return v, f


# ---------------------------------------------------------------- material tagging

# Mirrors CHAIN_MESH_MAX_DEPTH in build_fence_kit.py. The fabric plane is 4 mm
# thick, the rails 36 mm and the post 75 mm, so the largest |y| among a face's
# vertices separates them with 2.5x margin either way.
CHAIN_MESH_MAX_DEPTH = 0.005

# THE BARBED WIRE BREAKS THE ORIGINAL DEPTH-ONLY TEST, and this is the trap in
# this file. The strands and barbs are thin in Y exactly like the fabric is, so a
# depth-only test sweeps them into slot 1 and paints bare galvanised wire with the
# chain-link WEAVE texture - furry wire, and the same class of bug the existing
# kit's header records ("the post was made out of chain-link mesh").
#
# The disambiguator is HEIGHT, and it is clean rather than marginal: the fabric
# tops out at 1.80 m, and the lowest barbed vertex is WIRE_Z - BARB_REACH =
# 2.576 m. That is a 0.78 m gap with nothing in it, so no threshold in that span
# can be wrong.
BARB_MIN_Z = WIRE_Z - BARB_REACH - 0.005


def is_chainlink_fabric(coords):
    """True for faces belonging to the fabric infill plane, and only those."""
    if max(abs(c[1]) for c in coords) >= CHAIN_MESH_MAX_DEPTH:
        return False
    return max(c[2] for c in coords) < BARB_MIN_Z


# ---------------------------------------------------------------- main

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\fence-kit-barbed"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    # Where the kit is *expected* to live, if the process writing the FBX is not
    # allowed to create files there. See the two-directory note in the header.
    publish_dir = None
    if "--publish" in argv:
        publish_dir = argv[argv.index("--publish") + 1]
    os.makedirs(out_dir, exist_ok=True)
    if publish_dir:
        os.makedirs(publish_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)

    steel = (0.62, 0.64, 0.66)
    galv = (0.72, 0.74, 0.75)

    # (object name, geometry, slot-0 material name, slot-0 colour, fabric tagger)
    #
    # Names are suffixed ChainlinkBarbed / Steel_Barbed so nothing here can collide
    # with an existing prefab path in Assets/02_Shared/Prefabs/Props/Fences/.
    pieces = [
        ("Fence_Panel_ChainlinkBarbed_4m",
         panel_chainlink_barbed(), "M_FenceKit_PostSteel", galv, is_chainlink_fabric),
        ("Fence_Post_Steel_Barbed",
         make_post(), "M_FenceKit_PostSteel", galv, None),
    ]

    manifest = []
    for name, (verts, faces), slot0_name, colour, fabric_tag in pieces:
        for ob in list(bpy.data.objects):
            bpy.data.objects.remove(ob, do_unlink=True)

        ob = build_object(name, verts, faces)
        assign_material(ob, slot0_name, colour)

        fabric_faces = 0
        if fabric_tag is not None:
            assign_material(ob, "M_FenceKit_Chainlink", galv)
            mesh_verts = ob.data.vertices
            for poly in ob.data.polygons:
                if fabric_tag([mesh_verts[i].co for i in poly.vertices]):
                    poly.material_index = 1
                    fabric_faces += 1

        me = ob.data
        xs = [p.co.x for p in me.vertices]
        ys = [p.co.y for p in me.vertices]
        zs = [p.co.z for p in me.vertices]
        size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

        # Proof the fabric stayed in slot 1 and the wire did not follow it there.
        # The fabric plane is one box = 6 faces; anything else means the tagger
        # changed its mind, and that is worth failing loudly over because it is
        # invisible in the mesh and only shows up as a solid-steel or furry panel.
        if fabric_tag is not None and fabric_faces != 6:
            raise RuntimeError("FABRIC_TAG_UNEXPECTED name=%s faces=%d (expected 6) - refusing to export"
                               % (name, fabric_faces))

        ob.select_set(True)
        bpy.context.view_layer.objects.active = ob
        fbx = os.path.join(out_dir, name + ".fbx")
        bpy.ops.export_scene.fbx(
            filepath=fbx,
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

        manifest.append({
            "name": name,
            "verts": len(me.vertices),
            "tris": sum(len(p.vertices) - 2 for p in me.polygons),
            "size_x": round(size[0], 4),
            "size_y": round(size[1], 4),
            "size_z": round(size[2], 4),
            "pitch": PITCH,
            "slots": len(me.materials),
            "slot0": slot0_name,
            "fabric_faces": fabric_faces,
            "barb_overhang_x": round(BARB_OVERHANG_X, 4),
            "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
        })
        print("PIECE %s verts=%d slots=%d fabricFaces=%d size=(%.3f, %.3f, %.3f)" %
              (name, len(me.vertices), len(me.materials), fabric_faces,
               size[0], size[1], size[2]))

    # barbed-manifest.json, NOT kit-manifest.json. The base kit's manifest is the
    # record of all seven of ITS pieces; overwriting it with a two-piece variant
    # would quietly destroy the only machine-readable description of the pieces
    # this one is a variant OF. The preview script reads both.
    manifest_name = "barbed-manifest.json"
    with open(os.path.join(out_dir, manifest_name), "w") as fh:
        json.dump({
            "variant_of": "fence-kit",
            "pitch": PITCH,
            "post_h": POST_H,
            "barb_angle_deg": ARM_ANGLE_DEG,
            "barb_wire_z": round(WIRE_Z, 4),
            "pieces": manifest,
        }, fh, indent=2)

    # Copy into the kit directory the project actually reads. Only the FBX and the
    # manifest travel: nothing else is generated here.
    if publish_dir:
        published = []
        for entry in manifest:
            for leaf in (entry["name"] + ".fbx", manifest_name):
                src = os.path.join(out_dir, leaf)
                dst = os.path.join(publish_dir, leaf)
                if not os.path.exists(src):
                    continue
                shutil.copyfile(src, dst)
                if leaf.endswith(".fbx"):
                    published.append(leaf)
        print("KIT_PUBLISHED=" + ",".join(published))

    print("KIT_PITCH=%.3f KIT_POST_H=%.3f BARB_WIRE_Z=%.4f" % (PITCH, POST_H, WIRE_Z))
    print("KIT_PIECES=" + str(len(manifest)))
    print("KIT_OUT=" + out_dir)
    print("KIT_DONE")


main()
