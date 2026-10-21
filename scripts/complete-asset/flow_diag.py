"""WHY THE FLOW SHEET IS BLANK: print what the camera is and what is in front of it.

    blender -b --factory-startup --python scripts/complete-asset/flow_diag.py
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")


def say(message=""):
    print(message, flush=True)


def main():
    path = os.path.join(ROOT, "padded-armour", "Swat Armour_padded.blend")
    with bpy.data.libraries.load(path, link=False) as (source, target):
        target.objects = ["Swat Armour"]
    obj = bpy.data.objects.get("Swat Armour")
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    points = cut_report.world_points(obj)
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    say("FLOW_DIAG object=%s loc=%s scale=%s" % (obj.name, tuple(round(v, 3) for v in obj.location),
                                                 tuple(round(v, 3) for v in obj.scale)))
    say("FLOW_DIAG low=%s high=%s" % (tuple(round(v, 3) for v in low), tuple(round(v, 3) for v in high)))

    camera, centre, size = cut_report.setup_render(points)
    say("FLOW_DIAG Camera location=%s ortho=%s rot=%s"
        % (tuple(round(v, 3) for v in camera.location),
           round(camera.data.ortho_scale, 3),
           tuple(round(v, 3) for v in camera.rotation_euler)))

    # What does a ray from the camera hit? If the first hit is metres away and enormous, that is the problem.
    tree = cut_report.BVHTree.FromPolygons(points, cut_report.faces(obj), all_triangles=False) \
        if hasattr(cut_report, "BVHTree") else None
    if tree is None:
        from mathutils.bvhtree import BVHTree
        tree = BVHTree.FromPolygons(points, cut_report.faces(obj), all_triangles=False)
    direction = (centre - camera.location).normalized()
    location, _normal, index, distance = tree.ray_cast(camera.location, direction)
    say("FLOW_DIAG first_hit=%s distance=%s" % (location is not None, round(distance, 3) if distance else None))

    # And what does the frame actually contain? Count objects with faces in front of the camera.
    for other in bpy.data.objects:
        if other.type == "MESH":
            say("FLOW_DIAG mesh %s polys=%d hide_render=%s" % (other.name, len(other.data.polygons),
                                                               other.hide_render))
    say("FLOW_DIAG_DONE")


main()
