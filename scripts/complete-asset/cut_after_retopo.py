"""Cut the RETOPO mesh instead of the authored one, and measure whether the rules still find anything.

WHY THIS IS A REAL QUESTION AND NOT AN ORDERING PREFERENCE. The cut rules are geometry, and retopology replaces the
geometry: Quad Remesher rebuilds the surface as an even quad field, so a flat round disk sealing a boot shaft
becomes a grid of quads whose boundary is no longer a circle. Measured on the authored mesh the boot's ankle disks
score roundness 0.936 and 0.942; on the retopo of the same garment the best candidates are 0.630 and 0.618, which
is below the 0.90 the rule needs. So "cut after retopo" may find nothing at all, and that is worth showing rather
than arguing about.

WHAT IT DOES
  * appends `<Item>` - the retopo object - from `clothes-fit/swat-retopo/padded-<slug>/<Item>_padded.blend`, which
    is post-remesh, post-re-UV, post-bake and padded, i.e. the asset as it would ship;
  * runs the same two rules as `cut_apply_all.py` (flat round SEALS, and FILL PIECES with the two-tier rim rule);
  * reports, for both the retopo and its source in the same file, how many candidates each rule found, so the
    comparison is like for like;
  * renders front / top / bottom of the CUT retopo mesh.

    blender -b --factory-startup --python scripts/complete-asset/cut_after_retopo.py -- \
        --items "Swat Boots,Swat Gloves,Swat Helmet,Swat Pants,Swat Armour" \
        --out clothes-fit/cut-retopo.blend --render clothes-fit/cut-retopo.png
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")
PANEL_ASPECT = 1800 / 620.0   # the panel size set below; ortho_scale sizes the LONG axis
GAP_FACTOR = 0.28
LABEL_SCALE = 0.042

MIN_PIECE_ENCLOSED = 0.60
MIN_PIECE_SHARE = 0.010
WHOLE_PIECE_ENCLOSED = 0.90


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def padded_blend(name):
    path = os.path.join(ROOT, "padded-%s" % slug(name), "%s_padded.blend" % name)
    return path if os.path.exists(path) else ""


def append_object(blend, object_name):
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj


def analyse(name, obj, label):
    """Count what each rule would find, without changing anything."""
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    surface = sum(areas)
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    patches = cut_report.find_closing_patches(points, polys)
    cuts = [patch for patch in patches if patch["verdict"] == "cut"]
    best = max((patch["roundness"] for patch in patches), default=0.0)
    near = [patch for patch in patches if 0.60 <= patch["roundness"] < cut_report.CUT_MIN_ROUNDNESS]
    enclosed = cut_report.enclosed_faces(points, polys)
    fills = []
    for component in cut_report.surface_components(polys):
        inside = sum(1 for face in component if enclosed[face])
        share = inside / float(len(component))
        area = sum(areas[f] for f in component)
        if share >= MIN_PIECE_ENCLOSED and area >= MIN_PIECE_SHARE * surface:
            fills.append({"share": share, "faces": len(component), "area": area})
    say("  %-7s %4d v %4d f  %.4f m2  %2d opening(s)  seals: %d cut of %d (best roundness %.3f, %d in "
        "0.60-0.90)  fill pieces: %d"
        % (label, len(points), len(polys), surface, len(loops), len(cuts), len(patches), best, len(near),
           len(fills)))
    for patch in near:
        say("           near miss %s roundness %.3f area %.4f  -> %.2f short of the %.2f bar"
            % (patch["id"], patch["roundness"], patch["area"],
               cut_report.CUT_MIN_ROUNDNESS - patch["roundness"], cut_report.CUT_MIN_ROUNDNESS))
    return {"points": points, "polys": polys, "areas": areas, "surface": surface,
            "cuts": cuts, "fills": fills, "loops": len(loops), "patches": len(patches), "best": best}


def delete_faces(obj, doomed):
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


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, out_blend, out_png = [], "", ""
views, resolution = "front,top,bottom", 700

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
    else:
        i += 1

say("=" * 104)
say("CUT AFTER RETOPO  (the retopo mesh is cut; the authored source is only measured, for comparison)")
say("=" * 104)

rows = []
for name in items:
    blend = padded_blend(name)
    if not blend:
        say("RETOPO_SKIP %-13s no padded blend on disk" % name)
        continue
    retopo = append_object(blend, name)
    if retopo is None:
        say("RETOPO_SKIP %-13s %r not in %s" % (name, name, os.path.basename(blend)))
        continue
    retopo.name = name
    retopo.data.name = name + "_retopo_cut"
    source = append_object(blend, name + "_source")

    say("")
    say("ITEM %-13s  %s" % (name, os.path.basename(blend)))
    if source is not None:
        analyse(name + ":src", source, "source")
    stats = analyse(name + ":rtp", retopo, "retopo")

    doomed = set()
    for patch in stats["cuts"]:
        doomed.update(patch["faces"])
    seal_faces = len(doomed)
    enclosed = cut_report.enclosed_faces(stats["points"], stats["polys"])
    fill_faces = set()
    for component in cut_report.surface_components(stats["polys"]):
        inside = [face for face in component if enclosed[face]]
        share = len(inside) / float(len(component))
        area = sum(stats["areas"][f] for f in component)
        if share < MIN_PIECE_ENCLOSED or area < MIN_PIECE_SHARE * stats["surface"]:
            continue
        fill_faces.update(component if share >= WHOLE_PIECE_ENCLOSED else inside)
    doomed |= fill_faces

    area = sum(stats["areas"][f] for f in doomed)
    before = len(stats["polys"])
    removed = delete_faces(retopo, doomed)
    points = cut_report.world_points(retopo)
    polys = cut_report.faces(retopo)
    openings_after = len(cut_report.ordered_loops(cut_report.boundary_edges(polys)))
    say("  CUT    %d -> %d faces (-%d)  seals %d faces  fills %d faces  %.4f m2  openings %d -> %d"
        % (before, len(polys), removed, seal_faces, len(fill_faces), area, stats["loops"], openings_after))

    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    rows.append({"name": name, "object": retopo, "points": points, "polys": polys, "low": low, "high": high,
                 "seals": len(stats["cuts"]), "fills": len(fill_faces), "removed": removed})

if not rows:
    say("RETOPO_FAIL nothing appended")
    raise SystemExit(1)

cursor = 0.0
widest = 0.0
for row in rows:
    width = max(row["high"].x - row["low"].x, 1e-3)
    widest = max(widest, width)
    shift = cursor - row["low"].x
    row["object"].location.x += shift
    row["shift"] = shift
    row["centre_x"] = cursor + width / 2.0
    cursor += width + width * GAP_FACTOR
total = cursor
say("layout : %d item(s), %.3f m across" % (len(rows), total))

marker = cut_report.marker_material(0)
for row in rows:
    for index, ring in enumerate(cut_report.ordered_loops(cut_report.boundary_edges(row["polys"])), start=1):
        if len(ring) < 3:
            continue
        curve = cut_report.marker_curve("MARKER_open_%s_%d" % (row["name"].replace(" ", ""), index),
                                        row["points"], ring, radius=0.0035)
        curve.location.x += row["shift"]
        curve.data.materials.append(marker)

FACING = {"top": "up", "bottom": "down", "front": "front", "three_quarter": "front", "side": "front",
          "back": "front"}
labels = {}
for row in rows:
    size = max(widest * LABEL_SCALE, 0.02)
    text = "%s - %d seal(s) + %d fill, %d f" % (row["name"].replace("Swat ", ""), row["seals"],
                                                row["fills"], row["removed"])
    labels[row["name"]] = {}
    for facing in ("up", "down", "front"):
        labels[row["name"]][facing] = cut_report.make_label(
            text, "LABEL_%s_%d" % (facing, rows.index(row)), row["centre_x"],
            row["low"].y - 0.02, row["high"].z + size * 3.0, size, facing=facing)

keep = {row["object"].name for row in rows}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "ARMATURE"}:
        obj.hide_render = obj.name not in keep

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
    say("RETOPO_PANEL %-7s %s" % (view_name, path))
    return path


def stack(panel_paths, out_path):
    import numpy

    images = [bpy.data.images.load(path) for path in panel_paths]
    width, height = images[0].size
    blocks = []
    for image in images:
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        blocks.append(buffer.reshape(height, width, 4))
    combined = numpy.concatenate(list(reversed(blocks)), axis=0)
    sheet = bpy.data.images.new("cut_retopo_sheet", width=width, height=height * len(blocks), alpha=True)
    sheet.pixels.foreach_set(combined.ravel())
    sheet.filepath_raw = out_path
    sheet.file_format = "PNG"
    sheet.save()
    return out_path


if out_png:
    os.makedirs(os.path.dirname(os.path.abspath(out_png)) or ".", exist_ok=True)
    stem = os.path.abspath(out_png).rsplit(".", 1)[0]
    panels = [render_panel(view, "%s-%s.png" % (stem, view))
              for view in [v.strip() for v in views.split(",") if v.strip()]]
    say("RETOPO_SHEET %s" % (stack(panels, os.path.abspath(out_png)) if len(panels) > 1 else panels[0]))

if out_blend:
    os.makedirs(os.path.dirname(os.path.abspath(out_blend)) or ".", exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_blend))
    say("RETOPO_BLEND %s" % os.path.abspath(out_blend))

say("RETOPO_DONE items=%d" % len(rows))
