# Inventory of garments to run through the remesh/bake chain: geometry, UV truth, material wiring.
# Usage: blender --background --factory-startup <master.blend> --python AgentScripts/probe_garments.py -- Name1 Name2 ...
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
names = argv

print("COLLECTIONS %s" % [(c.name, [o.name for o in c.objects]) for c in bpy.data.collections])
print("SCENE_ROOT %s" % [o.name for o in bpy.context.scene.collection.objects])

bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()

for want in names:
    o = bpy.data.objects.get(want)
    if o is None:
        cands = [x.name for x in bpy.data.objects if x.type == "MESH" and want.lower()[:5] in x.name.lower()]
        print("MISSING|%s|close=%s" % (want, cands))
        continue
    ev = o.evaluated_get(dg)
    me = ev.to_mesh()
    uvs = [(l.name, len(l.data)) for l in me.uv_layers]
    print("OBJ|%s|verts=%d|polys=%d|dims=%s|uv=%s|mats=%s|vgroups=%d"
          % (o.name, len(me.vertices), len(me.polygons),
             tuple(round(v, 4) for v in o.dimensions), uvs,
             [m.name if m else None for m in o.data.materials], len(o.vertex_groups)))
    if me.uv_layers and len(me.uv_layers[0].data):
        d = me.uv_layers[0].data
        xs = [p.uv[0] for p in d]
        ys = [p.uv[1] for p in d]
        inside = sum(1 for p in d if 0.0 <= p.uv[0] <= 1.0 and 0.0 <= p.uv[1] <= 1.0)
        print("  UV|%s|u=[%.3f,%.3f]|v=[%.3f,%.3f]|inside01=%.1f%%"
              % (me.uv_layers[0].name, min(xs), max(xs), min(ys), max(ys), 100.0 * inside / len(d)))
    ev.to_mesh_clear()

    for m in o.data.materials:
        if m is None:
            continue
        print("  MAT|%s|use_nodes=%s" % (m.name, getattr(m, "use_nodes", False)))
        if not getattr(m, "use_nodes", False):
            continue
        has_principled = any(n.type == "BSDF_PRINCIPLED" for n in m.node_tree.nodes)
        print("    PRINCIPLED=%s" % has_principled)
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                img = n.image
                print("    TEX|%s|size=%s|cs=%s|packed=%s|to=%s"
                      % (img.name, tuple(img.size), img.colorspace_settings.name,
                         bool(img.packed_file),
                         sorted({lk.to_socket.name for out in n.outputs for lk in out.links})))
print("PROBE_DONE")
