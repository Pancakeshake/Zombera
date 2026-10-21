"""Lay a source object and its CUT result side by side in a blend, labelled, so the difference can be seen.

WHY A LINEUP AND NOT A NUMBER. `cut` prints a perimeter and a roundness, and neither says whether the opening
landed where a human wants it. The report is for measuring; this is for looking. It writes a .blend you can
open and orbit, plus one PNG of the same framing.

THE CUT IS REAL HERE. `cut` is report-only by design; this tool is the deliberate exception - it takes ONE
named candidate, cuts a DUPLICATE, and leaves the source untouched in the file. Nothing is ever applied to the
source object, so a lineup can be regenerated as often as you like.

    blender -b build26.blend --python scripts/complete-asset/cut_lineup.py -- \
        --object "Swat Gloves" --candidate P1 --out clothes-fit/cut-lineup.blend --render clothes-fit/cut-lineup.png
"""

import math
import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402 - the geometry lives there, and importing it runs nothing

argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

target, candidate, out_blend, out_png, view = "Swat Gloves", "P1", "", "", "three_quarter"
gap_factor, label_scale, explicit_plane, explicit_caps, no_marker = 0.22, 0.075, "", "", False
fragment_ratio = 0.2
i = 0
while i < len(tail):
    key = tail[i]
    if key == "--no-marker":
        no_marker = True
        i += 1
    elif key == "--drop-fragments" and i + 1 < len(tail):
        # Fraction of the largest piece below which a connected piece is treated as rubble from the cut. 0 keeps
        # everything, which is the right answer for an asset that legitimately has small separate parts.
        fragment_ratio = float(tail[i + 1])
        i += 2
    elif key == "--object" and i + 1 < len(tail):
        target = tail[i + 1]
        i += 2
    elif key == "--candidate" and i + 1 < len(tail):
        candidate = tail[i + 1].upper()
        i += 2
    elif key == "--cap" and i + 1 < len(tail):
        # `--cap pair`, or `--cap C7,C8`. A cap is a flat patch that CLOSES a tube - the boot's ankle disk -
        # and deleting it opens the boot without touching a single wall vertex.
        explicit_caps = tail[i + 1].strip()
        i += 2
    elif key == "--plane" and i + 1 < len(tail):
        # `z=0.163` - an EXACT plane. "Reproduce this cut" has to mean this: a fraction chosen by a score is a
        # suggestion, and no score knows how much boot shaft somebody wants to keep.
        explicit_plane = tail[i + 1].strip().lower()
        i += 2
    elif key == "--out" and i + 1 < len(tail):
        out_blend = tail[i + 1]
        i += 2
    elif key == "--render" and i + 1 < len(tail):
        out_png = tail[i + 1]
        i += 2
    elif key == "--view" and i + 1 < len(tail):
        view = tail[i + 1]
        i += 2
    else:
        i += 1


def say(msg=""):
    print(msg, flush=True)


def mesh_of(obj):
    return cut_report.world_points(obj), cut_report.faces(obj)


def aim(obj, x):
    """Slide an object so its world bounding-box centre lands on this X, and return the shift applied.

    Returning the shift is not tidiness: anything drawn IN THE SOURCE'S COORDINATES - the cut-ring marker is -
    has to be moved by the same amount, and computing that amount a second time from bounding boxes got it wrong
    twice. The marker ended up floating beside the boots, which is exactly the stray coloured outline that
    showed up in the viewport.
    """
    points = cut_report.world_points(obj)
    centre = (min(p.x for p in points) + max(p.x for p in points)) / 2.0
    delta = x - centre
    obj.location.x += delta
    return delta


def apply_plane(obj, plane_co, plane_no):
    """Open the mesh at the plane by deleting the side that is SMALLER, and return the ring that is left.

    Deleting the minor side is what makes this "open the end" rather than "cut the object in half": the cap
    beyond a glove's wrist is a small stub, while the hand is not. Which side is minor is COUNTED, not assumed -
    the sign of a plane normal relative to an object's own axes is exactly the kind of guess that has put this
    project's geometry backwards before.
    """
    import bmesh

    matrix = obj.matrix_world
    local_co = matrix.inverted() @ plane_co
    local_no = (matrix.inverted().to_3x3() @ plane_no).normalized()

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    try:
        positive = sum(1 for vertex in bm.verts if (vertex.co - local_co).dot(local_no) > 1e-9)
        negative = len(bm.verts) - positive
        # clear_inner removes the NEGATIVE side, clear_outer the POSITIVE one - verified by running it the wrong
        # way round first: `clear_outer=True` kept 376 of 1014 vertices, i.e. it kept the negative side. So the
        # smaller side is removed by clearing whichever it actually is, and which one that is gets COUNTED.
        remove_negative = negative < positive
        bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                               plane_co=local_co, plane_no=local_no,
                               clear_inner=remove_negative,
                               clear_outer=not remove_negative)
        # INDEX_UPDATE BEFORE READING ANY INDEX. The bisect creates vertices, and until the indices are rebuilt
        # every new one reports the same stale value - measured, that turned one ring into 33 fragments of
        # colliding indices.
        bm.verts.index_update()
        # THE RING IS THE BOUNDARY THAT LIES ON THE PLANE. A bare `link_faces == 1` scan also picks up every other
        # hole the mesh happens to have, and the gloves do have some - measured, that reported "29 openings" for
        # a cut that made two. The bisect puts its new vertices exactly on the plane, so a distance test
        # separates the ring this cut made from holes that were already there.
        def on_plane(vertex):
            return abs((vertex.co - local_co).dot(local_no)) < 1e-6

        boundary = [(edge.verts[0].index, edge.verts[1].index)
                    for edge in bm.edges
                    if len(edge.link_faces) == 1 and on_plane(edge.verts[0]) and on_plane(edge.verts[1])]
        points = [matrix @ vertex.co for vertex in bm.verts]
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()
    loops = cut_report.ordered_loops(boundary)
    return loops, points, (positive, negative, remove_negative)


def delete_faces(obj, face_indices, remove_loose=True):
    """Delete these faces (by index in obj.data.polygons) and the vertices left with nothing attached.

    DELETING FACES, NOT VERTICES, is what reproduces a hand cut: the patch's rim vertices are shared with the
    walls around it, so removing them too would eat a ring out of the boot. Deleting only the faces opens the
    tube and lets its interior vertices go, which is the 13-vertices / 26-faces measured on the hand edit.
    """
    import bmesh

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    doomed = [bm.faces[index] for index in face_indices if index < len(bm.faces)]
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    loose = [vertex for vertex in bm.verts if not vertex.link_faces]
    if remove_loose and loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.verts.index_update()
    boundary = [(edge.verts[0].index, edge.verts[1].index)
                for edge in bm.edges if len(edge.link_faces) == 1]
    matrix = obj.matrix_world
    points = [matrix @ vertex.co for vertex in bm.verts]
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return cut_report.ordered_loops(boundary), points, len(doomed), len(loose)


def mesh_islands(obj):
    """Vertex-index sets, one per connected piece, computed over the object's faces."""
    polys = cut_report.faces(obj)
    parent = {}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for face in polys:
        for vertex in face:
            parent.setdefault(vertex, vertex)
        for k in range(1, len(face)):
            union(face[0], face[k])
    groups = {}
    for vertex in parent:
        groups.setdefault(find(vertex), set()).add(vertex)
    return list(groups.values())


def drop_fragments(obj, ratio=0.2):
    """Delete connected pieces far smaller than the biggest one, and say exactly what went.

    A CUT CAN LEAVE RUBBLE THAT ITSELF MAKES A SECOND RING. The glove's wrist band is a SEPARATE 57-vertex shell
    from the 394-vertex glove, so a plane through both leaves the band's remnant floating at the cut and its own
    boundary reads as an inner circle - four rings for two gloves, and no amount of deleting "the smaller loop"
    fixes it, because the smaller loop belongs to a different piece entirely. Measured: the four islands after
    the cut are 394 / 394 / 57 / 57.
    """
    import bmesh

    groups = mesh_islands(obj)
    if len(groups) < 2:
        return []
    largest = max(len(group) for group in groups)
    doomed = [group for group in groups if len(group) < ratio * largest]
    if not doomed:
        return []
    gone = [(len(g), largest) for g in doomed]
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    targets = [bm.verts[index] for group in doomed for index in group if index < len(bm.verts)]
    bmesh.ops.delete(bm, geom=targets, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return gone


def boundary_loops_of(obj, min_verts=6):
    """The object's own open edges, ordered. Read AFTER the cut and after the rubble is gone, so the count that
    is reported and drawn is the count that exists."""
    polys = cut_report.faces(obj)
    counts = defaultdict(int)
    for face in polys:
        count = len(face)
        for k in range(count):
            a, b = face[k], face[(k + 1) % count]
            counts[(a, b) if a < b else (b, a)] += 1
    edges = [edge for edge, used in counts.items() if used == 1]
    loops = cut_report.ordered_loops(edges)
    return [loop for loop in loops if len(loop) >= min_verts], cut_report.world_points(obj)


def make_label(text, x, y, z, size, colour=(1.0, 1.0, 1.0)):
    """A text object facing -Y, so a camera on the -Y side reads it square.

    Blender's default text lies in the XY plane with its normal on +Z, so +90 degrees about X points that normal
    at -Y. Without it the label is edge-on and reads as a line.
    """
    curve = bpy.data.curves.new("label_%s" % text.split()[0].lower(), type="FONT")
    curve.body = text
    curve.align_x = "CENTER"
    curve.align_y = "TOP"
    curve.size = size
    obj = bpy.data.objects.new("label_%s" % text.split()[0].lower(), curve)
    obj.location = (x, y, z)
    obj.rotation_euler = (math.radians(90.0), 0.0, 0.0)
    bpy.context.scene.collection.objects.link(obj)
    material = bpy.data.materials.get("lineup_label") or bpy.data.materials.new("lineup_label")
    material.use_nodes = True
    tree = material.node_tree
    tree.nodes.clear()
    emission = tree.nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = (*colour, 1.0)
    emission.inputs["Strength"].default_value = 2.4
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    curve.materials.append(material)
    return obj


# ---------------------------------------------------------------------------------------------- build it
source = bpy.data.objects.get(target)
if source is None or source.type != "MESH":
    say("LINEUP_FAIL %s is not a mesh object in %s" % (target, bpy.data.filepath))
    raise SystemExit(1)

points, polys = mesh_of(source)
loops = [cut_report.measure(points, loop) for loop in cut_report.ordered_loops(
    cut_report.boundary_edges(polys))]
cut_report.classify(loops)

say("=" * 90)
say("CUT LINEUP  %s" % target)
say("=" * 90)
say("source : %d v  %d f  %d loop(s)" % (len(points), len(polys), len(loops)))
for loop in loops:
    say("  loop id=%d verts=%d perim=%.4f round=%.3f class=%s"
        % (loop["id"], loop["verts"], loop["perimeter"], loop["roundness"], loop["class"]))

if loops:
    say("LINEUP_FAIL %s already has %d opening(s), so there is no cap to remove. Applying a proposal needs a "
        "closed shell; run this on one that measures 0 loops." % (target, len(loops)))
    raise SystemExit(1)

proposals = cut_report.propose(source, points, polys)
if not proposals and not explicit_plane:
    say("LINEUP_FAIL no plane produced a ring worth cutting on %s" % target)
    raise SystemExit(1)

chosen_caps = []
chosen = None
if explicit_plane:
    name, _, text = explicit_plane.partition("=")
    name = name.strip()
    if name not in ("x", "y", "z"):
        say("LINEUP_FAIL --plane wants x=, y= or z=; got %r" % explicit_plane)
        raise SystemExit(1)
    value = float(text)
    axis = {"x": Vector((1, 0, 0)), "y": Vector((0, 1, 0)), "z": Vector((0, 0, 1))}[name]
    plane_co = axis * value
    loops, ring_points = cut_report.plane_ring(points, polys, plane_co, axis)
    if not loops:
        say("LINEUP_FAIL the plane %s=%s misses the mesh" % (name, value))
        raise SystemExit(1)
    metres = cut_report.measure(ring_points, loops[0])
    chosen = {"kind": "world", "label": name, "axis_vector": axis, "plane": plane_co, "normal": axis,
              "loops": len(loops), "points": ring_points,
              "loop": max(loops, key=len), "all_loops": loops,
              "perimeter": metres["perimeter"], "roundness": metres["roundness"],
              "at": value, "fraction": 0.0, "score": metres["roundness"], "verts": metres["verts"]}
    say("plane  : %s=%+.4f  (explicit)  %d ring(s), perim %.4f, round %.3f"
        % (name, value, chosen["loops"], metres["perimeter"], metres["roundness"]))
elif explicit_caps:
    caps = cut_report.find_closing_patches(points, polys)
    say("caps   : %d flat patch(es) found" % len(caps))
    for cap in caps:
        say("  %-3s faces=%-3d verts=%-3d ring=%-3d area=%.5f round=%.3f centre=(%+.3f,%+.3f,%+.3f)"
            % (cap["id"], cap["face_count"], cap["verts"], cap["verts_on_ring"], cap["area"],
               cap["roundness"], cap["centre"].x, cap["centre"].y, cap["centre"].z))
    wanted = [token.strip().upper() for token in explicit_caps.split(",") if token.strip()]
    if wanted == ["PAIR"]:
        # A PAIR IS TWO PATCHES AT THE SAME HEIGHT, MIRRORED ACROSS X - which is what "a pair of boots" means
        # geometrically. Among such pairs the ROUNDEST wins: a boot has more than one flat horizontal patch
        # inside it (a footbed as well as the ankle disk), and the two are close in face count, so area and
        # position do not separate them. Roundness does - measured 0.63/0.62 for the ankle disks against
        # 0.44/0.46 for the footbed.
        best_pair, best_roundness = [], -1.0
        for cap in caps:
            # INTERIOR ONLY, and this filter has to come first. The roundest flat patches on a boot by a clear
            # margin are the two little heel disks at the very bottom (0.87 against 0.62 for the ankle disks), so
            # ranking on roundness alone picked the wrong pair - twice.
            if not cap["interior"]:
                continue
            for other in caps:
                if other is cap or not other["interior"]:
                    continue
                if abs(cap["centre"].z - other["centre"].z) > 0.02:
                    continue
                if cap["centre"].x * other["centre"].x >= 0:
                    continue
                if abs(cap["area"] - other["area"]) > 0.5 * max(cap["area"], other["area"]):
                    continue
                mean = (cap["roundness"] + other["roundness"]) / 2.0
                if mean > best_roundness:
                    best_pair, best_roundness = [cap, other], mean
        chosen_caps = best_pair
        if not chosen_caps:
            say("LINEUP_FAIL no mirrored pair of flat patches at the same height")
            raise SystemExit(1)
        say("cap    : pair %s + %s  z=%.3f  roundness %.3f / %.3f  faces %d + %d"
            % (chosen_caps[0]["id"], chosen_caps[1]["id"], chosen_caps[0]["centre"].z,
               chosen_caps[0]["roundness"], chosen_caps[1]["roundness"],
               chosen_caps[0]["face_count"], chosen_caps[1]["face_count"]))
    else:
        chosen_caps = [cap for cap in caps if cap["id"] in wanted]
        if not chosen_caps:
            say("LINEUP_FAIL no cap %r among %s" % (explicit_caps, ", ".join(c["id"] for c in caps)))
            raise SystemExit(1)
else:
    say("candidates:")
    for rank, proposal in enumerate(proposals, start=1):
        say("  P%d axis=%s-%s fraction=%.2f rings=%d perim=%.4f round=%.3f score=%.3f"
            % (rank, proposal["kind"], proposal["label"], proposal["fraction"], proposal["loops"],
               proposal["perimeter"], proposal["roundness"], proposal["score"]))

    chosen = None
    for rank, proposal in enumerate(proposals, start=1):
        if "P%d" % rank == candidate:
            chosen = proposal
            break
    if chosen is None:
        say("LINEUP_FAIL no candidate %r among P1..P%d" % (candidate, len(proposals)))
        raise SystemExit(1)
    say("chosen : %s  axis=%s-%s  at=%+.4f  round=%.3f"
        % (candidate, chosen["kind"], chosen["label"], chosen["at"], chosen["roundness"]))

# The cut is applied to a COPY, and the copy is what moves. The source keeps its authored position until the
# very end, so a failed bisect cannot leave a half-cut original behind.
result = source.copy()
result.data = source.data.copy()
result.name = "%s_CUT" % target
bpy.context.scene.collection.objects.link(result)

if chosen_caps:
    # ---- delete the caps' FACES. This is the whole reproduction: no plane, no bisect, no wall vertex touched.
    face_indices = []
    for cap in chosen_caps:
        face_indices.extend(cap["faces"])
    _, _, faces_removed, verts_removed = delete_faces(result, face_indices)
    say("applied: deleted %d face(s) from %d cap(s); %d loose vertex/vertices went with them"
        % (faces_removed, len(chosen_caps), verts_removed))
else:
    _, _, sides = apply_plane(result, chosen["plane"], chosen["normal"])
    say("applied: removed the %s side (%d / %d vertices)"
        % ("negative" if sides[2] else "positive", min(sides[0], sides[1]), max(sides[0], sides[1])))

# ---- rubble first, then count. A cut through two shells (a glove and its separate wrist band) leaves the band's
# remnant behind, and its own boundary reads as a second, inner ring. The ring count, the markers and the label
# all come from what is actually left, AFTER the rubble is gone - not from a prediction made on the source.
for count, largest in drop_fragments(result, fragment_ratio):
    say("dropped: a %d-vertex fragment (the biggest piece is %d) - its own edge would read as an inner ring"
        % (count, largest))

final_loops, final_points = boundary_loops_of(result)
if not final_loops:
    say("LINEUP_FAIL the cut left no boundary at all")
    raise SystemExit(1)
final_loops.sort(key=len, reverse=True)
ring = final_loops[0]
ring_points = final_points
ring_measure = cut_report.measure(ring_points, ring)
openings = len(final_loops)
say("rings  : %d  (%s)" % (openings, ", ".join("%d verts" % len(loop) for loop in final_loops)))

# What the cut actually did to the mesh, stated separately from what it was predicted to do.
say("result : %d v  %d f  (%d fewer vertices, %d fewer faces than the source)"
    % (len(result.data.vertices), len(result.data.polygons),
       len(source.data.vertices) - len(result.data.vertices),
       len(source.data.polygons) - len(result.data.polygons)))
if len(result.data.polygons) >= len(source.data.polygons):
    say("LINEUP_FAIL the cut removed nothing")
    raise SystemExit(1)

# ---- layout. Source left, result right, labels above each, both measured off the SOURCE so the pair is
# comparable and the gap does not change with the result's own size.
width = max(p.x for p in points) - min(p.x for p in points)
gap = max(width * gap_factor, 0.05)
left_x = -(width + gap) / 2.0
right_x = (width + gap) / 2.0
aim(source, left_x)
moved = aim(result, right_x)

label_size = max(width * label_scale, 0.02)
top = max(p.z for p in points)
front = min(p.y for p in points) - 0.02
make_label("SOURCE  -  closed, 0 loops", left_x, front, top + label_size * 2.4, label_size)
make_label("CUT  -  %d opening(s), %.3f m" % (openings, ring_measure["perimeter"]),
           right_x, front, top + label_size * 2.4, label_size, colour=(1.0, 0.55, 0.25))

# The rims, drawn on the result only, so "where the cut is" needs no reading of the label. They are built in the
# SOURCE's coordinates, so they move by exactly the shift the result was given.
#
# EVERY chosen cap gets its own rim. Drawing only the longest one put a ring on one boot and left the other
# looking untouched, which reads as "half the cut failed".
marker_radius = max(width * 0.012, 0.003)
marker_names = []
# ONE MARKER PER RING THAT EXISTS, taken from the result's own edges - so caps, planes and rubble removal all
# report the same way, and the marker cannot disagree with the label.
rims = [(loop, chosen["normal"] if chosen else chosen_caps[0]["normal"]) for loop in final_loops]
# `--no-marker` leaves a clean blend. The rim marker is a diagnostic overlay, not part of the asset, and
# somebody inspecting the pair by hand does not necessarily want a stray curve object in the outliner.
for index, (rim, normal) in enumerate(rims if not no_marker else []):
    name = "MARKER_cut_rim_%d" % (index + 1)
    marker = cut_report.marker_curve(name, ring_points, rim, radius=marker_radius, normal=normal)
    marker.location.x += moved
    marker.data.materials.append(cut_report.marker_material(0))
    # PARENTED TO THE CUT COPY, so dragging the copy around keeps its rim attached. A marker that stays behind
    # when the object it annotates is moved is worse than no marker: it silently labels the wrong thing.
    bpy.context.view_layer.update()
    marker.parent = result
    marker.matrix_parent_inverse = result.matrix_world.inverted()
    marker_names.append(name)
if no_marker:
    say("marker : suppressed (--no-marker)")

# ---- isolate, frame, render.
hidden = cut_report.isolate(target)
for name in ["label_source", "label_cut", result.name] + marker_names:
    bpy.data.objects[name].hide_render = False
hidden.pop(target, None)

total = Vector((abs(right_x - left_x) + width, 1.0, top - min(p.z for p in points)))
camera, centre, size = cut_report.setup_render(points + ring_points)
camera.data.ortho_scale = max(total.x * 1.18, total.z * 1.6)
scene = bpy.context.scene
scene.render.resolution_x, scene.render.resolution_y = 1400, 800
scene.cycles.samples = 48

yaw, pitch = cut_report.VIEW_ANGLES.get(view, (-25.0, 0.0))
yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
direction = Vector((math.sin(yaw_r) * math.cos(pitch_r),
                    -math.cos(yaw_r) * math.cos(pitch_r),
                    math.sin(pitch_r)))
distance = camera.data.ortho_scale * 2.0 + 1.0
camera.location = Vector(((left_x + right_x) / 2.0, centre.y, centre.z)) + direction * distance
camera.rotation_euler = (Vector(((left_x + right_x) / 2.0, centre.y, centre.z))
                         - camera.location).to_track_quat("-Z", "Y").to_euler()

if out_png:
    os.makedirs(os.path.dirname(os.path.abspath(out_png)) or ".", exist_ok=True)
    scene.render.filepath = os.path.abspath(out_png)
    bpy.ops.render.render(write_still=True)
    say("LINEUP_IMAGE %s" % os.path.abspath(out_png))

if out_blend:
    os.makedirs(os.path.dirname(os.path.abspath(out_blend)) or ".", exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_blend))
    say("LINEUP_BLEND %s" % os.path.abspath(out_blend))

say("LINEUP_DONE verdict=PASS objects=2 labels=2")

