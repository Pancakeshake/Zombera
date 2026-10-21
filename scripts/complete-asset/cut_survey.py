"""Survey the cut on a whole garment set: one row, every item, its openings and its closing patches drawn.

WHY A SURVEY AND NOT FIVE REPORTS. A report answers "what loops does this mesh have" one asset at a time, and five
of those tell you numbers without telling you which asset is the odd one out. Laid out in a row with the loops
drawn, the odd one out is the one whose rings sit in the wrong place - which is how the boot cut got caught.

WHAT IS DRAWN, AND IN WHICH COLOUR:
  * cyan/green/... rings  - boundary loops the mesh ALREADY has (its openings)
  * salmon rings          - CLOSING PATCHES: flat surfaces that seal a tube. These are the `--cap` candidates, not
                            openings. Nothing is cut here; the survey is report-only like `cut` itself.

    blender -b --factory-startup --python scripts/complete-asset/cut_survey.py -- \
        --items "Swat Boots,Swat Gloves,Swat Helmet,Swat Pants,Swat Armour" \
        --out clothes-fit/cut-survey.blend --render clothes-fit/cut-survey.png
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402 - the geometry lives there, and importing it runs nothing

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")

argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, out_blend, out_png, view, resolution = [], "", "", "front,top,bottom", 700
label_scale, gap_factor = 0.055, 0.28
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
        view = tail[i + 1]
        i += 2
    elif key == "--res" and i + 1 < len(tail):
        resolution = int(tail[i + 1])
        i += 2
    else:
        i += 1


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
    """The blend that holds this item's AUTHORED mesh."""
    for kind in ("baked", "padded"):
        path = os.path.join(ROOT, "%s-%s" % (kind, slug(name)), "%s_%s.blend" % (name, kind))
        if os.path.exists(path):
            return path
    return ""


def append_source(name):
    """Append `<name>_source` from its baked blend, and return the new object.

    APPENDED RATHER THAN OPENED because the five sources live in five different files - the retopo work folders are
    per garment. One scene has to be assembled from them to see the set together.
    """
    blend = source_blend(name)
    if not blend:
        return None, "no baked or padded blend on disk"
    object_name = name + "_source"
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            available = [n for n in source.objects if "Swat" in n]
            return None, "%r not in %s (has: %s)" % (object_name, os.path.basename(blend),
                                                     ", ".join(available) or "no Swat objects")
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None, "append produced no object"
    # AN APPENDED OBJECT IS NOT IN THE SCENE. `libraries.load` puts the datablock in `bpy.data` and links it
    # nowhere, so it measures fine and renders as nothing - which is exactly how the first survey came out showing
    # rings and labels floating over empty space.
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj, ""


say("=" * 96)
say("CUT SURVEY  (report only - nothing is removed)")
say("=" * 96)

rows = []
for name in items:
    obj, problem = append_source(name)
    if obj is None:
        say("SURVEY_SKIP %-14s %s" % (name, problem))
        continue
    obj.name = name
    obj.data.name = name + "_survey"
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    loops = [cut_report.measure(points, loop)
             for loop in cut_report.ordered_loops(cut_report.boundary_edges(polys))]
    # `measure` returns the ring's own numbers and nothing else; the survey names each one so its marker can be
    # named after it. `cut_report`'s main assigns these inside `classify()`, which a survey does not need.
    for index, loop in enumerate(loops, start=1):
        loop["id"] = index
    patches = cut_report.find_closing_patches(points, polys)
    rows.append({"name": name, "object": obj, "points": points, "polys": polys,
                 "loops": loops, "patches": patches})
    say("%-14s %4d v %4d f  %d loop(s)  %d closing patch(es)"
        % (name, len(points), len(polys), len(loops), len(patches)))

if not rows:
    say("SURVEY_FAIL nothing appended")
    raise SystemExit(1)

# ---- layout: one row, left to right, each item placed by its own width so a wide item does not overlap its
# neighbour. Both the object and everything drawn on it move by the same shift.
cursor = 0.0
widest = 0.0
for row in rows:
    points = row["points"]
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    width = max(high.x - low.x, 1e-3)
    widest = max(widest, width)
    gap = width * gap_factor
    shift = cursor - low.x
    row["object"].location.x += shift
    row["shift"] = shift
    row["low"], row["high"], row["width"], row["centre_x"] = low, high, width, cursor + width / 2.0
    cursor += width + gap

total = cursor
say("layout : %d item(s), %.3f m across" % (len(rows), total))

# ---- draw. Two kinds of ring, and they differ in SHAPE as well as colour - a thin pastel line marks an opening
# the asset already has, a thick band marks a verdict. Colour alone was not enough: the palette used to hand out
# green to the second opening of every mesh, which is how a collar read as a cut instruction.
marker_index = 0
for row in rows:
    points, shift = row["points"], row["shift"]
    for loop in row["loops"]:
        name = "MARKER_loop_%s_%d" % (row["name"].replace(" ", ""), loop["id"])
        marker = cut_report.marker_curve(name, points, loop["order"], radius=0.0035,
                                        normal=loop["normal"])
        marker.location.x += shift
        # START AT 1: palette slot 0 is reserved. Sharing it made the first opening of every mesh look like a
        # patch - so a legend that says "salmon = something you could cut" was contradicted by the very ring the
        # asset already had.
        marker.data.materials.append(cut_report.marker_material(1 + marker_index % 7))
        marker_index += 1
    for patch in row["patches"]:
        name = "MARKER_patch_%s_%s" % (row["name"].replace(" ", ""), patch["id"])
        marker = cut_report.marker_curve(name, points, patch["ring"], radius=0.0085,
                                        normal=patch["normal"])
        marker.location.x += shift
        # GREEN = the rule says cut it open. RED = keep it sealed. A verdict is a decision, so it gets its own
        # two colours and never the decorative palette - otherwise "this is a ring" and "this is the cut" are
        # told apart only by position, which is how the salmon-for-everything version read.
        if patch["verdict"] == "cut":
            material = cut_report.marker_material_colour("verdict_cut", cut_report.VERDICT_CUT_RGB,
                                                         strength=3.0)
        else:
            material = cut_report.marker_material_colour("verdict_keep", cut_report.VERDICT_KEEP_RGB,
                                                         strength=2.2)
        marker.data.materials.append(material)
        marker_index += 1

# ---- labels: what each asset has, above it, so the row reads without the log.
#
# TWO SETS, one for each panel. A label lying flat faces +Z (readable from above) or -Z (readable from below), and
# one object cannot do both - so each panel gets its own set and the other is hidden for that render.
FACING = {"top": "up", "bottom": "down", "front": "front", "three_quarter": "front", "side": "front",
          "back": "front"}
labels = {}
for row in rows:
    size = max(widest * label_scale, 0.02)
    to_cut = sum(1 for patch in row["patches"] if patch["verdict"] == "cut")
    if row["loops"]:
        text = "%s  -  %d opening(s), %d to cut" % (row["name"], len(row["loops"]), to_cut)
    else:
        text = "%s  -  closed, %d to cut" % (row["name"], to_cut)
    index = rows.index(row)
    labels[row["name"]] = {}
    for facing in ("up", "down", "front"):
        label = cut_report.make_label(text, "LABEL_%s_%d" % (facing, index), row["centre_x"],
                                      row["low"].y - 0.02, row["high"].z + size * 3.0, size,
                                      facing=facing)
        labels[row["name"]][facing] = label
    for patch in row["patches"]:
        if patch["verdict"] != "cut":
            say("  keep %-3s %-46s round=%.2f area=%.4f" % (patch["id"], patch["why"],
                                                            patch["roundness"], patch["area"]))
        else:
            say("  CUT  %-3s %-46s round=%.2f area=%.4f" % (patch["id"], patch["why"],
                                                            patch["roundness"], patch["area"]))

# ---- legend. The sheet has been misread twice, both times on colour, so it now states its own key.
#
# ONE COPY, FACING THE FRONT PANEL. A label lying flat cannot face up and down at once, so each facing needs its own
# object - and both flat copies land on top of the item labels: the down-facing one collided in the bottom panel,
# and the up-facing one crossed the pants/armour labels in the top panel (measured, one render each). The key only
# has to be read once, and the front panel has clear space above the row.
legend_size = max(widest * label_scale, 0.02)
_legend_text = ("green band = cut open      red band = keep sealed      "
                "thin pastel line = an opening the asset already has")
legend = {"front": cut_report.make_label(_legend_text, "LABEL_legend_front", total / 2.0,
                                         min(row["low"].y for row in rows) - 0.02,
                                         min(row["low"].z for row in rows) - legend_size * 4.0,
                                         legend_size, facing="front")}

# ---- frame and render. The keep-set is set EXPLICITLY, in both directions.
#
# Two things had to be got right here, both found by the render coming out empty twice:
#   * hiding per row (inside the row loop) meant row 0 hid the gloves and row 1 hid the boots, so by the end
#     everything was hidden;
#   * and `hide_render` is not false by default on an APPENDED object - it comes in from the file it came from,
#     and the retopo work blends were written with their garments hidden for proof renders. So the survey has to
#     clear the flag on what it wants, not only set it on what it does not.
survey_names = {row["object"].name for row in rows}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "ARMATURE"}:
        obj.hide_render = obj.name not in survey_names

# The points were measured BEFORE each object was shifted, so every bounding box has to be taken in the shifted
# frame or the camera frames the row it was assembled from rather than the one on screen.
shifted = [(p + Vector((row["shift"], 0.0, 0.0))) for row in rows for p in row["points"]]
low = Vector((min(p.x for p in shifted), min(p.y for p in shifted), min(p.z for p in shifted)))
high = Vector((max(p.x for p in shifted), max(p.y for p in shifted), max(p.z for p in shifted)))
centre = (low + high) / 2.0

camera, _centre, size = cut_report.setup_render(shifted)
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
    """Aim the camera for one view, show only the labels that face it, and render."""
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
    for facing, label in legend.items():
        label.hide_render = facing != wanted
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    say("SURVEY_PANEL %-7s %s" % (view_name, path))
    return path


def stack(panel_paths, out_path):
    """Stack the panels into ONE picture, top view above bottom view.

    Composed here rather than in another tool because Blender ships numpy and the alternative is an extra host
    dependency for concatenating two arrays. Blender's image buffers are BOTTOM-UP, so the panel that should
    appear at the top of the sheet goes LAST in the array.
    """
    import numpy

    images = [bpy.data.images.load(path) for path in panel_paths]
    width, height = images[0].size
    if any(tuple(image.size) != (width, height) for image in images):
        return ""
    rows_px = []
    for image in images:
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        rows_px.append(buffer.reshape(height, width, 4))
    # panel_paths[0] is the TOP view; bottom-up means it becomes the LAST block.
    combined = numpy.concatenate(list(reversed(rows_px)), axis=0)
    sheet = bpy.data.images.new("cut_survey_sheet", width=width, height=height * len(rows_px), alpha=True)
    sheet.pixels.foreach_set(combined.ravel())
    sheet.filepath_raw = out_path
    sheet.file_format = "PNG"
    sheet.save()
    return out_path


if out_png:
    os.makedirs(os.path.dirname(os.path.abspath(out_png)) or ".", exist_ok=True)
    stem = os.path.abspath(out_png).rsplit(".", 1)[0]
    wanted_views = [v.strip() for v in view.split(",") if v.strip()]
    panels = [render_panel(name, "%s-%s.png" % (stem, name)) for name in wanted_views]
    if len(panels) > 1:
        sheet = stack(panels, os.path.abspath(out_png))
        say("SURVEY_SHEET %s" % (sheet or "failed to stack"))
    else:
        say("SURVEY_IMAGE %s" % panels[0])

if out_blend:
    os.makedirs(os.path.dirname(os.path.abspath(out_blend)) or ".", exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_blend))
    say("SURVEY_BLEND %s" % os.path.abspath(out_blend))

say("SURVEY_DONE verdict=PASS items=%d" % len(rows))
