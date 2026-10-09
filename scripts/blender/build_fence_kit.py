"""
Parametric modular fence kit generator - headless Blender.

WHY A SCRIPT AND NOT BLENDER MCP: a fence kit is parametric (pitch, height, rib
profile). A script is re-runnable and diffable; interactive tool calls are not,
and every tweak would be a hand-sculpt. Measured cost of a full run: ~4 s.

CONTRACT THIS OUTPUT MUST SATISFY (from the existing city fence placer,
CityPrefabResidentialLotBuilder.Fences.cs + StreamingNavMeshBlockerSources.cs):

  * Pivot at BASE CENTRE - Y=0 is the foot of the fence. The placer sets the
    transform position to ground height and the mesh must sit on it.
  * WIDTH ALONG LOCAL X. The placer applies
        LookRotation(dir, up) * Euler(0, 90, 0)
    which maps the prefab's local +X onto the run direction (reversed). So the
    panel's length is X, its height is Y, its thickness is Z.
  * Piece length is measured as |SnapSocket_Right.x - SnapSocket_Left.x| and
    falls back to renderer bounds X. Both are `pitch` here, so they agree.
  * ONE RENDERER PER PIECE. Posts and rails are welded into the panel mesh on
    purpose: fences are already 40% of every renderer in the world (51,435 of
    130,178), so a separate post object per joint would be a real regression.

Run:
  blender --background --factory-startup --python build_fence_kit.py -- --out <dir>
"""

import bpy
import bmesh
import json
import math
import os
import sys


# ---------------------------------------------------------------- mesh helpers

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


def add_corrugated_sheet(v, f, x0, x1, z0, z1, y_centre, amplitude, pitch, thickness):
    """
    A solid ribbed sheet: a triangle-wave centreline swept vertically, given real
    thickness so it has front AND back surfaces. Ribs run along Z, which is how a
    Colorbond sheet is profiled. Amplitude is small on purpose - at gameplay
    distance the read comes from the vertical shadow lines, not the depth.
    """
    half = thickness * 0.5
    periods = max(1, int(round((x1 - x0) / pitch)))
    steps = periods * 2
    step_x = (x1 - x0) / steps

    fb, bb, ft, bt = [], [], [], []
    for i in range(steps + 1):
        x = x0 + i * step_x
        yc = y_centre + (amplitude if i % 2 == 0 else -amplitude)

        fb.append(len(v)); v.append((x, yc - half, z0))
        bb.append(len(v)); v.append((x, yc + half, z0))
        ft.append(len(v)); v.append((x, yc - half, z1))
        bt.append(len(v)); v.append((x, yc + half, z1))

    for i in range(steps):
        f.append((fb[i], fb[i + 1], ft[i + 1], ft[i]))
        f.append((bb[i + 1], bb[i], bt[i], bt[i + 1]))
        f.append((ft[i], ft[i + 1], bt[i + 1], bt[i]))
        f.append((fb[i + 1], fb[i], bb[i], bb[i + 1]))

    f.append((fb[0], ft[0], bt[0], bb[0]))
    f.append((fb[steps], bb[steps], bt[steps], ft[steps]))


def add_paling_run(v, f, x0, x1, y0, y1, z0, z1, board_w, gap):
    """Vertical timber boards with an even gap, centred in the span."""
    span = x1 - x0
    count = max(1, int(math.floor((span + gap) / (board_w + gap))))
    used = count * board_w + (count - 1) * gap
    cursor = x0 + (span - used) * 0.5
    for _ in range(count):
        add_box(v, f, cursor, cursor + board_w, y0, y1, z0, z1)
        cursor += board_w + gap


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


# Marks the faces belonging to the chain-link INFILL PLANE rather than its post
# and rails. Membership is decided by the face's VERTEX depth, never by face
# index and never by face centre:
#
#   * A face-index range would be at the mercy of the bmesh normal-recalculation
#     pass, which rebuilds the mesh. Geometry cannot be reordered.
#   * The face CENTRE is also wrong, and silently so: every face perpendicular to
#     Y has its centre at y=0 by symmetry, so a centre test sweeps the post's
#     four side faces and the rails' side faces into the infill. That produced
#     slots=2 faces/slot=0:8,1:22 when the true split is 24 structural / 6 plane.
#
# The plane is 4 mm thick, the rails 36 mm and the post 75 mm, so the largest
# |y| among a face's vertices separates them with 2.5x margin either way.
CHAIN_MESH_MAX_DEPTH = 0.005


def is_chainlink_infill(coords):
    return max(abs(c[1]) for c in coords) < CHAIN_MESH_MAX_DEPTH


# ---------------------------------------------------------------- kit pieces

def panel_paling(pitch, height, post_w=0.100, board_w=0.100, board_t=0.020,
                 gap=0.006, rail_t=0.045, rail_h=0.090):
    """
    Timber paling panel: one full post on the leading edge, two rails behind,
    palings to one face. Standard Australian paling construction.
    The post is on ONE edge only - a post on both edges would place two
    coincident boxes at every joint and z-fight. See the report for the
    consequence at a run's terminus.
    """
    v, f = [], []
    half = pitch * 0.5
    post_x0 = -half
    post_x1 = -half + post_w

    add_box(v, f, post_x0, post_x1, -post_w * 0.5, post_w * 0.5, 0.0, height + 0.05)

    rail_x0 = post_x1
    rail_x1 = half
    rail_front = -rail_t * 0.5
    for rz in (0.35, height - 0.35):
        add_box(v, f, rail_x0, rail_x1, rail_front, rail_front + rail_t,
                rz - rail_h * 0.5, rz + rail_h * 0.5)

    pale_y0 = rail_front + rail_t
    add_paling_run(v, f, rail_x0, rail_x1, pale_y0, pale_y0 + board_t,
                   0.02, height, board_w, gap)
    return v, f


def panel_sheet(pitch, fence_h, post_h, post_w=0.065, rib_pitch=0.190,
                rib_amp=0.012, sheet_t=0.006):
    """Colorbond-style ribbed sheet panel: steel post, two rails, one full sheet."""
    v, f = [], []
    half = pitch * 0.5
    post_x0 = -half
    post_x1 = -half + post_w

    add_box(v, f, post_x0, post_x1, -post_w * 0.5, post_w * 0.5, 0.0, post_h)
    for rz in (0.08, fence_h - 0.08):
        add_box(v, f, post_x1, half, -0.030, 0.030, rz - 0.020, rz + 0.020)

    add_corrugated_sheet(v, f, post_x1, half, 0.03, fence_h - 0.03,
                         0.0, rib_amp, rib_pitch, sheet_t)
    return v, f


def panel_chainlink(pitch, fence_h, post_h, post_w=0.075, rail_r=0.018,
                    mesh_t=0.002, cap_h=0.020, cap_over=0.010):
    """
    Chain-link: a capped post, top and bottom rail, and a THIN PLANE for the
    mesh. The wire is never modelled - it is an alpha-cutout texture on that
    plane, which is why this piece is 32 vertices instead of thousands.

    THE POST IS THE POINT. In a chain-link fence the post is the only solid
    vertical element, so it has to silhouette. It is 75 mm - between the kit's
    100 mm timber and 65 mm steel posts - and it stands 50 mm PROUD of the top
    rail under a cap. An earlier version was 60 mm and flush with the rail,
    which read as "there is no post here at all".
    """
    v, f = [], []
    half = pitch * 0.5

    # The post is kept INSIDE the span so the mesh bounds are exactly `pitch`.
    # The placer falls back to renderer-bounds width when sockets are absent, so
    # bounds that overhang the pitch would silently space every piece too far.
    post_x0 = -half

    add_box(v, f, post_x0, post_x0 + post_w, -post_w * 0.5, post_w * 0.5,
            0.0, post_h - cap_h)
    # The cap overhangs in +X and in depth only. Overhanging in -X would push the
    # piece past `pitch` and break the width contract the placer depends on.
    add_box(v, f, post_x0, post_x0 + post_w + cap_over,
            -(post_w * 0.5 + cap_over), post_w * 0.5 + cap_over,
            post_h - cap_h, post_h)

    add_box(v, f, post_x0, half, -rail_r, rail_r, fence_h - rail_r * 2, fence_h)
    add_box(v, f, post_x0, half, -rail_r, rail_r, 0.0, rail_r * 2)

    add_box(v, f, post_x0 + post_w, half - rail_r, -mesh_t, mesh_t,
            rail_r * 2, fence_h - rail_r * 2)
    return v, f


def make_post(total_h, w, cap_h=0.030, cap_overhang=0.012):
    """Standalone post, sized to the kit's uniform total height."""
    v, f = [], []
    half = w * 0.5
    add_box(v, f, -half, half, -half, half, 0.0, total_h - cap_h)
    add_box(v, f, -half - cap_overhang, half + cap_overhang,
            -half - cap_overhang, half + cap_overhang,
            total_h - cap_h, total_h)
    return v, f


def make_rail(length, rail_t=0.045, rail_h=0.090):
    v, f = [], []
    half = length * 0.5
    add_box(v, f, -half, half, -rail_t * 0.5, rail_t * 0.5,
            -rail_h * 0.5, rail_h * 0.5)
    return v, f


def add_brace(v, f, x0, z0, x1, z1, y0, y1, width):
    """
    A rectangular brace running diagonally in the XZ plane, as eight explicit
    corners. Built this way rather than as a stack of axis-aligned boxes: a
    shallow diagonal made of boxes reads as a staircase, which is exactly what
    the first preview render showed.
    """
    dx, dz = x1 - x0, z1 - z0
    length = math.hypot(dx, dz)
    if length < 1e-6:
        return
    ux, uz = dx / length, dz / length
    nx, nz = -uz * width * 0.5, ux * width * 0.5

    corners = [
        (x0 + nx, z0 + nz),
        (x1 + nx, z1 + nz),
        (x1 - nx, z1 - nz),
        (x0 - nx, z0 - nz),
    ]

    i = len(v)
    for cx, cz in corners:
        v.append((cx, y0, cz))
    for cx, cz in corners:
        v.append((cx, y1, cz))

    f.append((i + 0, i + 1, i + 2, i + 3))
    f.append((i + 7, i + 6, i + 5, i + 4))
    for k in range(4):
        a, b = k, (k + 1) % 4
        f.append((i + a, i + 4 + a, i + 4 + b, i + b))


def make_gate(pitch, height, post_w=0.100, frame=0.070):
    """A matching gate panel: outer frame plus a diagonal brace."""
    v, f = [], []
    half = pitch * 0.5
    y0, y1 = -frame * 0.5, frame * 0.5
    base = 0.02

    add_box(v, f, -half, half, y0, y1, base, base + frame)
    add_box(v, f, -half, half, y0, y1, height - frame, height)
    add_box(v, f, -half, -half + frame, y0, y1, base, height)
    add_box(v, f, half - frame, half, y0, y1, base, height)

    inset = 0.015
    add_brace(v, f,
              -half + frame, base + frame + inset,
              half - frame, height - frame - inset,
              y0, y1, frame * 0.85)
    return v, f


# ---------------------------------------------------------------- main

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = r"A:\Zombera\artifacts\blender\fence-kit"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]
    os.makedirs(out_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    # ONE module height for the whole kit. Every panel is exactly H_POST tall, so
    # the styles are interchangeable mid-run and read as a single fence system
    # rather than three unrelated props. Chain-link previously stood at 2.40 m
    # against the others' 1.85 m, which made it a different object, not a variant.
    H_FENCE = 1.80   # top of the infill / top rail
    H_POST = 1.85    # top of the post, uniform across every piece

    PITCH_PALING = 3.0
    PITCH_SHEET = 4.0

    timber = (0.42, 0.30, 0.20)
    steel = (0.62, 0.64, 0.66)
    galv = (0.72, 0.74, 0.75)
    sheet = (0.30, 0.32, 0.34)   # placeholder for a Colorbond tint

    # (object name, geometry, slot-0 material name, slot-0 colour, infill tagger)
    #
    # The material NAME is explicit rather than derived from the object name. The
    # previous derivation took the last underscore segment, which gave the paling
    # "M_FenceKit_3m" and the sheet AND chain-link both "M_FenceKit_4m" - two
    # different surfaces silently sharing one Unity material.
    #
    # The 5th field marks faces that get a SECOND slot. Only chain-link uses it:
    # its post and rails are solid steel, and only the infill plane carries the
    # alpha-cutout weave. Giving the whole piece one slot made the post out of
    # chain-link mesh.
    pieces = [
        ("Fence_Panel_Paling_3m", panel_paling(PITCH_PALING, H_FENCE),
         "M_FenceKit_Timber", timber, None),
        ("Fence_Panel_Sheet_4m", panel_sheet(PITCH_SHEET, H_FENCE, H_POST),
         "M_FenceKit_Sheet", sheet, None),
        ("Fence_Panel_Chainlink_4m", panel_chainlink(PITCH_SHEET, H_FENCE, H_POST),
         "M_FenceKit_PostSteel", galv, is_chainlink_infill),
        ("Fence_Post_Timber", make_post(H_POST, 0.100), "M_FenceKit_Timber", timber, None),
        ("Fence_Post_Steel", make_post(H_POST, 0.065), "M_FenceKit_PostSteel", galv, None),
        ("Fence_Rail_Timber", make_rail(PITCH_PALING), "M_FenceKit_Timber", timber, None),
        ("Fence_Gate_3m", make_gate(PITCH_PALING, H_FENCE), "M_FenceKit_Timber", timber, None),
    ]

    manifest = []
    for name, (verts, faces), slot0_name, colour, infill_tag in pieces:
        for ob in list(bpy.data.objects):
            bpy.data.objects.remove(ob, do_unlink=True)

        ob = build_object(name, verts, faces)
        assign_material(ob, slot0_name, colour)

        infill_faces = 0
        if infill_tag is not None:
            assign_material(ob, "M_FenceKit_Chainlink", galv)
            verts = ob.data.vertices
            for poly in ob.data.polygons:
                if infill_tag([verts[i].co for i in poly.vertices]):
                    poly.material_index = 1
                    infill_faces += 1

        me = ob.data
        xs = [p.co.x for p in me.vertices]
        ys = [p.co.y for p in me.vertices]
        zs = [p.co.z for p in me.vertices]
        size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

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
            "slots": len(me.materials),
            "slot0": slot0_name,
            "infill_faces": infill_faces,
            "bytes": os.path.getsize(fbx) if os.path.exists(fbx) else -1,
        })
        print("PIECE %s verts=%d slots=%d infillFaces=%d size=(%.3f, %.3f, %.3f)" %
              (name, len(me.vertices), len(me.materials), infill_faces,
               size[0], size[1], size[2]))

    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({"pieces": manifest}, fh, indent=2)

    print("KIT_PIECES=" + str(len(manifest)))
    print("KIT_OUT=" + out_dir)
    print("KIT_DONE")


main()
