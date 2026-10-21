# List every mesh in a blend, flagging anything that looks like the camo pants.
# Usage: blender --background --factory-startup <master.blend> --python AgentScripts/master_pants_probe.py
import bpy

print("TOTAL_OBJECTS", len(bpy.data.objects))
print("TOTAL_MESHES", len(bpy.data.meshes))

for o in sorted(bpy.data.objects, key=lambda x: x.name.lower()):
    if o.type != "MESH":
        continue
    n = o.name.lower()
    tag = "  <<<" if ("camo" in n or "pant" in n) else ""
    print(
        "MESH|%s|v=%d|p=%d|uv=%s|mats=%s|hide_vp=%s|hide_render=%s|coll=%s%s"
        % (
            o.name,
            len(o.data.vertices),
            len(o.data.polygons),
            [l.name for l in o.data.uv_layers],
            [m.name if m else None for m in o.data.materials],
            o.hide_viewport,
            o.hide_render,
            [c.name for c in o.users_collection],
            tag,
        )
    )

print("IMAGES", [(i.name, i.size[0], i.size[1]) for i in bpy.data.images])
print("PROBE_DONE")
