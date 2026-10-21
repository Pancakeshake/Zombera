"""APPLY the cuts for real on every item and render the result: seals deleted, openings swept hollow.

WHY THIS EXISTS. Two operations are now measured and between them they cover most of the five SWAT items:

  * SEAL    - a flat, round patch that closes a tube. Deleting it turns the shell into a tube. Exact on the boots
              (C3/C4), the gloves (C3/C4), the pants (C18/C19/C20) and the armour's hem (C25).
  * SWEEP   - an opening big enough to be a way in, swept INTO the object, deleting only the interior geometry in
              its path. Directions derive themselves: a collar's normal points down into the torso, a helmet
              opening's points up into the crown. This is the hollowing.

Everything the rules select is applied here, including the ones known to be wrong (the armour's arm end caps), so
the picture shows what the rules actually do rather than what they are supposed to do.

Nothing about the authored mesh is written back: each source is APPENDED, cut, and left in this file only.

    blender -b --factory-startup --python scripts/complete-asset/cut_apply_all.py -- \
        --items "Swat Boots,Swat Gloves,Swat Helmet,Swat Pants,Swat Armour" \
        --out clothes-fit/cut-applied.blend --render clothes-fit/cut-applied.png
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402 - geometry lives there; importing it runs nothing

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")
PANEL_ASPECT = 1800 / 620.0   # the panel size set below; ortho_scale sizes the LONG axis
GAP_FACTOR = 0.28
LABEL_SCALE = 0.042


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def source_blend(name):
    for kind in ("baked", "padded"):
        path = os.path.join(ROOT, "%s-%s" % (kind, slug(name)), "%s_%s.blend" % (name, kind))
        if os.path.exists(path):
            return path
    return ""


def append_source(name):
    """Append `<name>_source` and LINK it - an appended datablock is in bpy.data and in no scene."""
    blend = source_blend(name)
    if not blend:
        return None, "no baked or padded blend on disk"
    object_name = name + "_source"
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None, "%r not in %s" % (object_name, os.path.basename(blend))
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None, "append produced no object"
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj, ""


def delete_faces(obj, doomed):
    """Remove faces by polygon index, and any vertex or edge the removal orphans."""
    if not doomed:
        return 0
    mesh = obj.data
    before = len(mesh.polygons)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    victims = [bm.faces[index] for index in sorted(doomed) if index < len(bm.faces)]
    bmesh.ops.delete(bm, geom=victims, context="FACES")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    return before - len(mesh.polygons)


def loop_count(points, polys):
    return len(cut_report.ordered_loops(cut_report.boundary_edges(polys)))


def rim_report(polys, faces):
    """The boundary a face set leaves behind: how many loops, and how big the largest is.

    A fill's rim is ONE ring, so a partial removal should report a single loop of about twenty vertices - the shape
    a hand selection draws round the inside. If it reports several, the removal is not one clean opening.
    """
    from collections import defaultdict

    counts = defaultdict(int)
    for index in faces:
        face = polys[index]
        n = len(face)
        for k in range(n):
            a, b = face[k], face[(k + 1) % n]
            counts[(a, b) if a < b else (b, a)] += 1
    loops = cut_report.ordered_loops([edge for edge, used in counts.items() if used == 1])
    if not loops:
        return "closed"
    sizes = sorted((len(loop) for loop in loops), reverse=True)
    return "%d loop(s): %s verts" % (len(loops), "+".join(str(size) for size in sizes[:4]))


# ------------------------------------------------------------------------------------------------------- args
argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, out_blend, out_png = [], "", ""
views, resolution = "front,top,bottom", 700
min_opening, roundness = cut_report.MIN_OPENING_SHARE, cut_report.CUT_MIN_ROUNDNESS
# A piece is a MODELLED THING, so it is removed whole or not at all. This replaces the swept prism, which was a
# volume test and therefore took any surface crossing the column: measured, it deleted 7 faces of the helmet's
# mask (piece 4, 46.5% enclosed, the front of the helmet) while leaving the armour's neck filled, because the
# neck has no opening for a sweep to start from - the fill is what closes it.
#
# The share is what separates a plug from a detail: the armour's neck fill is 65.9% enclosed and the helmet's
# interior plate 92.9%, while every external piece (mask 46.5%, pouches 26-56%) is below the line.
#
# SHARE ALONE IS NOT ENOUGH, measured: at 60% the pants hand back two 10-face details at 70% and 60% enclosed.
# Size separates them and nothing else does - the neck fill is 4.3% of the garment's surface and the helmet's
# plate 5.2%, while those two details are 0.16% and 0.21%. So a fill has to be BOTH mostly enclosed and big
# enough to matter, which is the same shape of gate as MIN_OPENING_SHARE.
MIN_PIECE_ENCLOSED = 0.60
MIN_PIECE_SHARE = 0.010
# TWO TIERS, because "remove the piece" and "remove the inside of the piece" are different questions and the
# measurement answers it. The helmet's interior plate is 92.9% enclosed - it IS a plug, and taking it whole is
# correct. The armour's neck piece is 65.9% enclosed because it is a COLLAR with a fill welded to its inner rim:
# taking it whole deletes the collar, which is the piece the wearer sees. So above this share the piece is a plug
# and goes; below it, only the enclosed faces go and the outward-facing rim survives.
WHOLE_PIECE_ENCLOSED = 0.90
do_seals, do_sweeps, do_pieces = True, False, True

i = 0
while i < len(tail):
    key = tail[i]
    if key == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--out" and i + 1 < len(tail):
        out_blend = tail[i + 1]
        i += 2
    elif key == "--render" and i + 1 < len(tail):
        out_png = tail[i + 1]
        i += 2
    elif key == "--view" and i + 1 < len(tail):
        views = tail[i + 1]
        i += 2
    elif key == "--res" and i + 1 < len(tail):
        resolution = int(tail[i + 1])
        i += 2
    elif key == "--min-opening" and i + 1 < len(tail):
        min_opening = float(tail[i + 1])
        i += 2
    elif key == "--roundness" and i + 1 < len(tail):
        roundness = float(tail[i + 1])
        i += 2
    elif key == "--no-seals":
        do_seals = False
        i += 1
    elif key == "--no-sweeps":
        do_sweeps = False
        i += 1
    elif key == "--sweeps":
        do_sweeps = True
        i += 1
    elif key == "--no-pieces":
        do_pieces = False
        i += 1
    elif key == "--piece-share" and i + 1 < len(tail):
        MIN_PIECE_SHARE = float(tail[i + 1])
        i += 2
    else:
        i += 1

say("=" * 104)
say("CUT APPLIED  seals deleted, openings swept hollow  (sources are appended; nothing is written back)")
say("=" * 104)

rows = []
for name in items:
    obj, problem = append_source(name)
    if obj is None:
        say("APPLY_SKIP %-13s %s" % (name, problem))
        continue
    obj.name = name
    obj.data.name = name + "_cut"

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    surface = sum(areas)
    openings_before = loop_count(points, polys)
    faces_before = len(polys)

    seal_faces = set()
    seal_patches = 0
    if do_seals:
        for patch in cut_report.find_closing_patches(points, polys):
            if patch["verdict"] == "cut" and patch["roundness"] >= roundness:
                seal_faces.update(patch["faces"])
                seal_patches += 1

    swept_faces = set()
    sweep_rows = []
    if do_sweeps:
        swept_faces, sweep_rows, _surface = cut_report.hollow_from_loops(
            points, polys, min_share=min_opening)

    piece_faces = set()
    piece_rows = []
    if do_pieces:
        enclosed = cut_report.enclosed_faces(points, polys)
        for component in cut_report.surface_components(polys):
            inside = [face for face in component if enclosed[face]]
            share = len(inside) / float(len(component))
            area = sum(areas[f] for f in component)
            if share < MIN_PIECE_ENCLOSED or area < MIN_PIECE_SHARE * surface:
                continue
            whole = share >= WHOLE_PIECE_ENCLOSED
            doomed_piece = set(component) if whole else set(inside)
            piece_faces.update(doomed_piece)
            centre = sum((cut_report.face_centroid(points, polys[f]) for f in doomed_piece),
                         Vector((0.0, 0.0, 0.0))) / len(doomed_piece)
            piece_rows.append({"faces": len(doomed_piece), "whole": whole, "share": share,
                               "centre": centre, "area": sum(areas[f] for f in doomed_piece),
                               "rim": rim_report(polys, doomed_piece)})

    doomed = seal_faces | swept_faces | piece_faces
    seal_area = sum(areas[index] for index in seal_faces)
    swept_area = sum(areas[index] for index in swept_faces)
    piece_area = sum(areas[index] for index in piece_faces)
    doomed_area = sum(areas[index] for index in doomed)
    removed = delete_faces(obj, doomed)

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    openings_after = loop_count(points, polys)

    say("")
    say("APPLY %-13s %4d -> %4d faces (-%d)  openings %d -> %d  removed %.4f m2 (%.1f%%)"
        % (name, faces_before, len(polys), removed, openings_before, openings_after,
           doomed_area, 100.0 * doomed_area / max(surface, 1e-12)))
    if do_seals:
        say("  SEALS  %d patch(es)  %d faces  %.4f m2" % (seal_patches, len(seal_faces), seal_area))
    for row in piece_rows:
        say("  PIECE  %3d faces  %.4f m2  %.1f%% enclosed  %s  rim %s  centre (%+.3f %+.3f %+.3f)"
            % (row["faces"], row["area"], 100.0 * row["share"],
               "PLUG (whole piece)" if row["whole"] else "fill only, rim kept",
               row["rim"], row["centre"].x, row["centre"].y, row["centre"].z))
    for row in sweep_rows:
        say("  SWEEP  opening %.4f m2 (%.1f%% of surface) dir (%+.2f %+.2f %+.2f) -> %2d interior faces "
            "%.4f m2" % (row["opening"], 100.0 * row["share"], row["axis"].x, row["axis"].y, row["axis"].z,
                         len(row["faces"]), row["area"]))
    if not sweep_rows and do_sweeps:
        say("  SWEEP  no opening large enough (threshold %.1f%% of surface)" % (100.0 * min_opening))

    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    rows.append({"name": name, "object": obj, "points": points, "polys": polys, "low": low, "high": high,
                 "seals": seal_patches, "seal_faces": len(seal_faces), "sweeps": len(sweep_rows),
                 "pieces": len(piece_rows), "removed": removed, "area": doomed_area})

if not rows:
    say("APPLY_FAIL nothing appended")
    raise SystemExit(1)

# ---- layout: one row, left to right, each item placed by its own width.
cursor = 0.0
widest = 0.0
for row in rows:
    width = max(row["high"].x - row["low"].x, 1e-3)
    widest = max(widest, width)
    shift = cursor - row["low"].x
    row["object"].location.x += shift
    row["shift"] = shift
    row["width"] = width
    row["centre_x"] = cursor + width / 2.0
    cursor += width + width * GAP_FACTOR
total = cursor
say("layout : %d item(s), %.3f m across" % (len(rows), total))

# ---- one thin pale ring on every opening the cut created, so the holes read even where the interior is dark.
marker = cut_report.marker_material(0)
for row in rows:
    shift = row["shift"]
    for index, ring in enumerate(cut_report.ordered_loops(cut_report.boundary_edges(row["polys"])), start=1):
        if len(ring) < 3:
            continue
        curve = cut_report.marker_curve("MARKER_open_%s_%d" % (row["name"].replace(" ", ""), index),
                                        row["points"], ring, radius=0.0035)
        curve.location.x += shift
        curve.data.materials.append(marker)

# ---- labels, one set per facing.
FACING = {"top": "up", "bottom": "down", "front": "front", "three_quarter": "front", "side": "front",
          "back": "front"}
labels = {}
for row in rows:
    size = max(widest * LABEL_SCALE, 0.02)
    parts = []
    if row["seals"]:
        parts.append("%d seal%s" % (row["seals"], "" if row["seals"] == 1 else "s"))
    if row["sweeps"]:
        parts.append("%d sweep%s" % (row["sweeps"], "" if row["sweeps"] == 1 else "s"))
    if row["pieces"]:
        parts.append("%d fill piece%s" % (row["pieces"], "" if row["pieces"] == 1 else "s"))
    inside = " + ".join(parts) if parts else "nothing"
    # SHORT NAME AND A SHORT SUFFIX. "Swat Armour - 29 seal(s) removed, 41 faces" ran past the right edge of the
    # sheet and through its neighbour's label; the counts are in the log, the picture only needs to identify the row.
    text = "%s - %s, %d f" % (row["name"].replace("Swat ", ""), inside, row["removed"])
    labels[row["name"]] = {}
    for facing in ("up", "down", "front"):
        labels[row["name"]][facing] = cut_report.make_label(
            text, "LABEL_%s_%d" % (facing, rows.index(row)), row["centre_x"],
            row["low"].y - 0.02, row["high"].z + size * 3.0, size, facing=facing)

# ---- frame, render, stack. The keep-set is set explicitly in both directions: an APPENDED object arrives with
# whatever `hide_render` the retopo work blend was written with.
applied_names = {row["object"].name for row in rows}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "ARMATURE"}:
        obj.hide_render = obj.name not in applied_names

shifted = [(p + Vector((row["shift"], 0.0, 0.0))) for row in rows for p in row["points"]]
low = Vector((min(p.x for p in shifted), min(p.y for p in shifted), min(p.z for p in shifted)))
high = Vector((max(p.x for p in shifted), max(p.y for p in shifted), max(p.z for p in shifted)))
centre = (low + high) / 2.0

camera, _centre, _size = cut_report.setup_render(shifted)
# THE ORTHO SCALE MUST COVER BOTH AXES. It used to be `max(width * 1.06, height * 1.9)`, which reads as a 2x margin
# and is not: ortho_scale sizes the LARGER image axis, so the vertical extent a 1800x620 panel can show is
# `ortho_scale / 2.9`. With five items the row was wide enough to hide that; with two the frame cut the top off the
# armour, which is exactly where the neck it was checked against sits.
camera.data.ortho_scale = max((high.x - low.x) * 1.06, (high.z - low.z) * PANEL_ASPECT * 1.06)
scene = bpy.context.scene
scene.render.resolution_x, scene.render.resolution_y = 1800, 620
scene.cycles.samples = 40
distance = camera.data.ortho_scale * 2.0 + 1.0


def render_panel(view_name, path):
    yaw, pitch = cut_report.VIEW_ANGLES.get(view_name, (0.0, 0.0))
    yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
    direction = Vector((math.sin(yaw_r) * math.cos(pitch_r),
                        -math.cos(yaw_r) * math.cos(pitch_r),
                        math.sin(pitch_r)))
    camera.location = centre + direction * distance
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
    wanted = FACING.get(view_name, "front")
    for row in rows:
        for facing, label in labels[row["name"]].items():
            label.hide_render = facing != wanted
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    say("APPLY_PANEL %-7s %s" % (view_name, path))
    return path


def stack(panel_paths, out_path):
    """Stack panels into one sheet. Blender's buffers are BOTTOM-UP, so panel 0 becomes the LAST block."""
    import numpy

    images = [bpy.data.images.load(path) for path in panel_paths]
    width, height = images[0].size
    blocks = []
    for image in images:
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        blocks.append(buffer.reshape(height, width, 4))
    combined = numpy.concatenate(list(reversed(blocks)), axis=0)
    sheet = bpy.data.images.new("cut_applied_sheet", width=width, height=height * len(blocks), alpha=True)
    sheet.pixels.foreach_set(combined.ravel())
    sheet.filepath_raw = out_path
    sheet.file_format = "PNG"
    sheet.save()
    return out_path


if out_png:
    os.makedirs(os.path.dirname(os.path.abspath(out_png)) or ".", exist_ok=True)
    stem = os.path.abspath(out_png).rsplit(".", 1)[0]
    wanted = [v.strip() for v in views.split(",") if v.strip()]
    panels = [render_panel(view, "%s-%s.png" % (stem, view)) for view in wanted]
    say("APPLY_SHEET %s" % (stack(panels, os.path.abspath(out_png)) if len(panels) > 1 else panels[0]))

if out_blend:
    os.makedirs(os.path.dirname(os.path.abspath(out_blend)) or ".", exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_blend))
    say("APPLY_BLEND %s" % os.path.abspath(out_blend))

say("APPLY_DONE items=%d" % len(rows))
