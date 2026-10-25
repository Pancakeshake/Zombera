"""Print where the two gloves actually sit in the file, so a camera can be aimed at them.

    blender -b clothes-fit\\gloves\\perfect-glove-uv.blend --python AgentScripts\\glove_where.py
"""

import bpy

for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    if obj.type not in ("MESH", "ARMATURE", "EMPTY"):
        continue
    loc = obj.matrix_world.translation
    if obj.type == "MESH":
        corners = [obj.matrix_world @ v.co for v in obj.data.vertices]
        if not corners:
            continue
        xs = [c.x for c in corners]
        ys = [c.y for c in corners]
        zs = [c.z for c in corners]
        centre = ((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2)
        size = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
        print("MESH %-28s origin=(%.3f, %.3f, %.3f) centre=(%.3f, %.3f, %.3f) size=(%.3f, %.3f, %.3f) verts=%d"
              % (obj.name, loc.x, loc.y, loc.z, centre[0], centre[1], centre[2],
                 size[0], size[1], size[2], len(corners)), flush=True)
    else:
        print("%-8s %-28s origin=(%.3f, %.3f, %.3f)" % (obj.type, obj.name, loc.x, loc.y, loc.z), flush=True)
