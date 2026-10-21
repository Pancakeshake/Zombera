"""Open a fitted blend in the Blender GUI ready for hand editing.

Runs on startup, changes NOTHING in the file (no save), and only touches the viewport: material-preview
shading, a three-quarter view framed on the male boots, and the boot object selected and active so the
gizmo is already on the thing being looked at. Every step is guarded - a viewport API that moved in a new
Blender version must not stop the file from opening.

  blender.exe <file.blend> --python AgentScripts/OpenBootsForEdit.py
"""

import math
import sys

import bpy
from mathutils import Vector

_argv = sys.argv
_tail = _argv[_argv.index("--") + 1:] if "--" in _argv else []
TARGET = _tail[0] if _tail else "Camo_boots_M"


def log(msg):
    print("OPEN %s" % msg)


def frame_on(objs):
    """Frame the viewport on one object, or on the UNION of several.

    A list matters when the file holds more than one thing worth looking at: the two UMA bodies stand ~1.8 m apart
    in X, so framing a single one leaves the other off-screen and a "show me both genders" review shows one.
    """
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type != "VIEW_3D":
                continue
            for space in area.spaces:
                if space.type != "VIEW_3D":
                    continue
                space.shading.type = "MATERIAL"
                space.overlay.show_floor = True
                if not objs:
                    continue
                r3d = space.region_3d
                if r3d is None:
                    continue
                dg = bpy.context.evaluated_depsgraph_get()
                pts = []
                for obj in objs:
                    ev = obj.evaluated_get(dg)
                    me = ev.to_mesh()
                    pts.extend(obj.matrix_world @ v.co for v in me.vertices)
                    ev.to_mesh_clear()
                if not pts:
                    continue
                lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
                hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
                centre = (lo + hi) * 0.5
                size = max((hi - lo).x, (hi - lo).y, (hi - lo).z)
                r3d.view_location = centre
                r3d.view_distance = size * 1.5
                # `view_rotation` maps the camera's +Z (its BACKWARD axis) to this vector, so pass the
                # direction FROM the target TO the camera. This body faces -Y, so a camera at (-Y) with a
                # little -X and some height is the front three-quarter that shows the laces. Passing
                # (+X, +Y) instead frames the character's back, which is exactly what the first launch did.
                r3d.view_rotation = Vector((-0.45, -0.86, 0.28)).to_track_quat("Z", "Y")
                r3d.view_perspective = "PERSP"
                log("framed %s at %s, distance %.3f"
                    % ("+".join(o.name for o in objs), tuple(round(v, 3) for v in centre),
                       r3d.view_distance))


targets = [bpy.data.objects.get(n.strip()) for n in TARGET.split(",") if n.strip()]
targets = [o for o in targets if o is not None]
for target in targets:
    try:
        bpy.context.view_layer.objects.active = target
        target.select_set(True)
    except Exception as exc:                       # noqa: BLE001 - never block the GUI on this
        log("select failed: %s" % exc)
if not targets:
    log("no %s in this file" % TARGET)

try:
    frame_on(targets)
except Exception as exc:                           # noqa: BLE001
    log("viewport setup failed: %s" % exc)

# say what is in the file, so the console is a usable summary for whoever opens it
log("--- scene inventory")
for coll in bpy.data.collections:
    meshes = [o for o in coll.objects if o.type == "MESH"]
    if not meshes:
        continue
    log("collection %r: %d mesh object(s)" % (coll.name, len(meshes)))
    for o in sorted(meshes, key=lambda o: o.name):
        log("    %-22s %5d verts  %5d polys  parent=%-10s hide_viewport=%s"
            % (o.name, len(o.data.vertices), len(o.data.polygons),
               o.parent.name if o.parent else "-", o.hide_viewport))
log("done")
