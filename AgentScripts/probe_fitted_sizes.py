"""Evaluated world size of every fitted garment, plus the transform product that should produce it.

  blender -b <file.blend> --python AgentScripts\probe_fitted_sizes.py
"""
import bpy

bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()

for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if ob.type != "MESH" or not (ob.name.endswith("_M") or ob.name.endswith("_F")):
        continue
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    size = (max(p.x for p in pts) - min(p.x for p in pts),
            max(p.y for p in pts) - min(p.y for p in pts),
            max(p.z for p in pts) - min(p.z for p in pts))
    ev.to_mesh_clear()
    mw2 = ob.matrix_world
    prod = ob.parent.matrix_world @ ob.matrix_parent_inverse @ ob.matrix_basis if ob.parent else ob.matrix_basis
    print("FS|%s|eval_size=(%.3f,%.3f,%.3f)|mw_scale=(%.3f,%.3f,%.3f)|product_scale=(%.3f,%.3f,%.3f)|matches=%s"
          % (ob.name, size[0], size[1], size[2],
             mw2.to_scale().x, mw2.to_scale().y, mw2.to_scale().z,
             prod.to_scale().x, prod.to_scale().y, prod.to_scale().z,
             all(abs(a - b) < 1e-5 for a, b in zip(mw2.to_scale(), prod.to_scale()))))
print("FS_END")
