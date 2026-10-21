"""Snapshot what the applied cut actually removed, and fingerprint the meshes so a later hand edit diffs exactly.

WHY THIS FILE EXISTS. The applied mesh is the thing being judged, and a judgement is only reproducible if the
state it was made on is recorded. So this writes a JSON fingerprint per item (vertex digest, face digest, area,
openings, pieces) AND names what is MISSING against the authored source - because "we removed the collar" is a
statement about an absence, and an absence has no geometry of its own until you diff it.

Nothing is modified and nothing is written back to the source blends.

    blender -b clothes-fit/cut-applied3.blend --factory-startup \
        --python scripts/complete-asset/armour_snapshot.py -- \
        --items "Swat Armour,Swat Helmet" --json clothes-fit/cut-applied3-snapshot.json
"""

import hashlib
import json
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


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


def local_points(obj):
    """Object-space vertices.

    THE DIFF MUST BE IN LOCAL SPACE. `cut_apply_all` lays the items out in a row by moving `location`, so the
    applied copy's world coordinates are shifted by a different amount per item - compared in world space every
    face looks missing, and the first run of this script reported all 886 of 886 faces removed for that reason.
    """
    return [vertex.co.copy() for vertex in obj.data.vertices]


def digest(obj):
    """A fingerprint that changes if any vertex moves or any face changes - the identity of a mesh state."""
    points = local_points(obj)
    polys = cut_report.faces(obj)
    vertex_text = "|".join("%.5f,%.5f,%.5f" % (p.x, p.y, p.z) for p in points)
    face_text = "|".join(",".join(str(v) for v in face) for face in polys)
    return hashlib.sha256((vertex_text + "#" + face_text).encode("utf-8")).hexdigest()[:16]


def key(point, places=4):
    return (round(point.x, places), round(point.y, places), round(point.z, places))


def describe(points, polys, faces):
    if not faces:
        return None
    subset = [points[i] for face in faces for i in polys[face]]
    low = Vector((min(p.x for p in subset), min(p.y for p in subset), min(p.z for p in subset)))
    high = Vector((max(p.x for p in subset), max(p.y for p in subset), max(p.z for p in subset)))
    return {"faces": len(faces), "area": round(sum(cut_report.polygon_area(points, polys[i])
                                                   for i in faces), 5),
            "low": [round(v, 4) for v in low], "high": [round(v, 4) for v in high],
            "extent": [round(v, 4) for v in (high - low)],
            "centre": [round(v, 4) for v in ((low + high) / 2.0)]}


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, json_path = [], ""
i = 0
while i < len(tail):
    if tail[i] == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif tail[i] == "--json" and i + 1 < len(tail):
        json_path = tail[i + 1]
        i += 2
    else:
        i += 1

scene_file = bpy.data.filepath
say("=" * 104)
say("SNAPSHOT  %s" % os.path.basename(scene_file))
say("=" * 104)

report = {"file": scene_file, "items": {}}

for name in items:
    applied = bpy.data.objects.get(name)
    if applied is None:
        say("SNAP_SKIP %-13s not in this file" % name)
        continue
    blend = ""
    for kind in ("baked", "padded"):
        candidate = os.path.join(ROOT, "%s-%s" % (kind, slug(name)), "%s_%s.blend" % (name, kind))
        if os.path.exists(candidate):
            blend = candidate
            break
    source = append_object(blend, name + "_source") if blend else None

    points = cut_report.world_points(applied)
    polys = cut_report.faces(applied)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    pieces = cut_report.surface_components(polys)

    entry = {"applied": {"verts": len(points), "faces": len(polys),
                         "area": round(sum(areas), 5), "openings": len(loops),
                         "opening_areas": sorted(round(cut_report.newell(points, ring)[1], 4)
                                                 for ring in loops)[-4:],
                         "pieces": len(pieces), "digest": digest(applied)}}
    say("")
    say("ITEM %-13s %4d v %4d f  area %.4f m2  %d opening(s)  %d piece(s)  digest %s"
        % (name, len(points), len(polys), sum(areas), len(loops), len(pieces), entry["applied"]["digest"]))

    if source is not None:
        source_points = cut_report.world_points(source)
        source_polys = cut_report.faces(source)
        source_areas = [cut_report.polygon_area(source_points, face) for face in source_polys]
        # Local space both sides: the applied copy has been moved by the row layout and the source has not.
        applied_local = local_points(applied)
        source_local = local_points(source)
        surviving = {key(cut_report.face_centroid(applied_local, face)) for face in polys}
        missing = [index for index, face in enumerate(source_polys)
                   if key(cut_report.face_centroid(source_local, face)) not in surviving]
        say("  source     %4d v %4d f  area %.4f m2  digest %s"
            % (len(source_points), len(source_polys), sum(source_areas), digest(source)))
        entry["source"] = {"verts": len(source_points), "faces": len(source_polys),
                           "area": round(sum(source_areas), 5), "digest": digest(source)}

        # Group the missing faces by connectivity, in the SOURCE topology, so each removal is nameable.
        mask = [index in set(missing) for index in range(len(source_polys))]
        regions = []
        for group in cut_report.connected_patches(source_polys, mask):
            info = describe(source_points, source_polys, group)
            info["faces"] = len(group)
            regions.append(info)
        regions.sort(key=lambda region: region["area"], reverse=True)
        entry["removed"] = {"faces": len(missing),
                            "area": round(sum(source_areas[i] for i in missing), 5),
                            "regions": regions}
        say("  REMOVED    %4d f  %.4f m2 in %d region(s)"
            % (len(missing), sum(source_areas[i] for i in missing), len(regions)))
        for rank, region in enumerate(regions, start=1):
            say("    region %-2d %3d f  %6.4f m2  extent %.3f x %.3f x %.3f  centre (%+.3f %+.3f %+.3f)"
                % (rank, region["faces"], region["area"], region["extent"][0], region["extent"][1],
                   region["extent"][2], region["centre"][0], region["centre"][1], region["centre"][2]))

    report["items"][name] = entry

if json_path:
    os.makedirs(os.path.dirname(os.path.abspath(json_path)) or ".", exist_ok=True)
    with open(os.path.abspath(json_path), "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("")
    say("SNAP_JSON %s" % os.path.abspath(json_path))

say("SNAP_DONE items=%d" % len(report["items"]))
