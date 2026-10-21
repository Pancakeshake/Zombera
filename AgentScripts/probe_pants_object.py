# Deep probe of one garment object: transform, dimensions, groups, modifiers, material wiring, UV stats.
# Usage: blender --background --factory-startup <file.blend> --python AgentScripts/probe_pants_object.py -- Camo_Pants
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
name = argv[0] if argv else "Camo_Pants"

o = bpy.data.objects.get(name)
if o is None:
    print("MISSING|%s" % name)
    print("CANDIDATES|%s" % [x.name for x in bpy.data.objects if x.type == "MESH"])
    sys.exit(0)

print("OBJ|name=%s|type=%s" % (o.name, o.type))
print("  parent=%s|parent_type=%s" % (o.parent.name if o.parent else None, o.parent_type))
print("  loc=%s" % (tuple(round(v, 5) for v in o.location),))
print("  rot_euler=%s" % (tuple(round(v, 5) for v in o.rotation_euler),))
print("  scale=%s" % (tuple(round(v, 5) for v in o.scale),))
print("  dimensions=%s" % (tuple(round(v, 5) for v in o.dimensions),))
print("  matrix_world_translation=%s" % (tuple(round(v, 5) for v in o.matrix_world.translation),))

bb = [o.matrix_world @ Vector(c) for c in o.bound_box]
lo = Vector((min(v.x for v in bb), min(v.y for v in bb), min(v.z for v in bb)))
hi = Vector((max(v.x for v in bb), max(v.y for v in bb), max(v.z for v in bb)))
print("  world_bbox_min=%s" % (tuple(round(v, 4) for v in lo),))
print("  world_bbox_max=%s" % (tuple(round(v, 4) for v in hi),))

me = o.data
print("  verts=%d polys=%d loops=%d" % (len(me.vertices), len(me.polygons), len(me.loops)))
tris = sum(len(p.vertices) - 2 for p in me.polygons)
quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
print("  tris=%d quads=%d quad_pct=%.1f%%" % (tris, quads, 100.0 * quads / max(1, len(me.polygons))))
print("  vertex_groups=%d %s" % (len(o.vertex_groups), [g.name for g in o.vertex_groups][:12]))
print("  modifiers=%s" % [(m.name, m.type) for m in o.modifiers])
print("  shape_keys=%s" % (bool(me.shape_keys),))

for l in me.uv_layers:
    uv = l.data
    if len(uv) == 0:
        # A named-but-empty UV layer: remeshers leave one behind. Treat it as NO UVs, not as present.
        print("  UVLAYER|%s|active=%s|render=%s|EMPTY (0 loops of data)" % (l.name, l.active, l.active_render))
        continue
    xs = [d.uv[0] for d in uv]
    ys = [d.uv[1] for d in uv]
    inside = sum(1 for d in uv if 0.0 <= d.uv[0] <= 1.0 and 0.0 <= d.uv[1] <= 1.0)
    print(
        "  UVLAYER|%s|active=%s|render=%s|u=[%.3f,%.3f]|v=[%.3f,%.3f]|inside01=%.1f%%"
        % (l.name, l.active, l.active_render, min(xs), max(xs), min(ys), max(ys), 100.0 * inside / max(1, len(uv)))
    )

for slot in o.material_slots:
    m = slot.material
    print("  MATSLOT|%s|mat=%s" % (slot.name, m.name if m else None))
    if not m or not m.use_nodes:
        continue
    for n in m.node_tree.nodes:
        if n.type == "TEX_IMAGE":
            img = n.image
            print(
                "    TEX|node=%s|img=%s|size=%s|cs=%s|links_to=%s|file=%s"
                % (
                    n.name,
                    img.name if img else None,
                    tuple(img.size) if img else None,
                    img.colorspace_settings.name if img else None,
                    sorted({lk.to_socket.name for out in n.outputs for lk in out.links}),
                    bool(img.filepath) if img else None,
                )
            )
print("PROBE_DONE")
