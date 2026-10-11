"""Inspect the imported city: which materials are on what, and at what tiling.

Written because "work on the concrete style" needs to start from what the export
actually contains. The scene was built by a pipeline with three known soft spots -
FBX material names not matching the texture dump, a 2 m texture tile repeated over
long street runs, and only three materials carrying maps - and it is cheaper to
measure which of those is biting than to restyle a scene that has a data problem
underneath it.

Reports, per material: how many meshes use it, the total surface area, and whether
it has an albedo / normal / roughness map wired, plus the UV bounds over those
meshes so the tiling can be reasoned about in metres.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/inspect_city.py
"""

import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

BLEND = r"A:\Zombera\zombera_city_export\CityBlocks.blend"


def _has(nt, kind, socket=None):
    for n in nt.nodes:
        if n.type != kind:
            continue
        if kind == "TEX_IMAGE" and (n.image is None):
            continue
        if socket:
            inp = n.inputs.get(socket) if hasattr(n, "inputs") else None
            if inp is not None and inp.is_linked:
                return True
        else:
            return True
    return False


def _bsdf_input(mat, name):
    for n in mat.node_tree.nodes:
        if n.type == 'BSDF_PRINCIPLED' and name in n.inputs:
            return n.inputs[name]
    return None


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    # material name -> [mesh count, polys, uv bounds]
    stats = {}
    for o in bpy.context.scene.objects:
        if o.type != 'MESH' or not o.data.materials:
            continue
        uvs = o.data.uv_layers.active
        u0 = v0 = 1e9
        u1 = v1 = -1e9
        if uvs:
            for d in uvs.data:
                u0 = min(u0, d.uv[0]); u1 = max(u1, d.uv[0])
                v0 = min(v0, d.uv[1]); v1 = max(v1, d.uv[1])
        for m in o.data.materials:
            if m is None:
                continue
            e = stats.setdefault(m.name, [0, 0, [1e9, 1e9, -1e9, -1e9]])
            e[0] += 1
            e[1] += len(o.data.polygons)
            if uvs:
                e[2][0] = min(e[2][0], u0); e[2][1] = min(e[2][1], v0)
                e[2][2] = max(e[2][2], u1); e[2][3] = max(e[2][3], v1)

    print("MATERIALS=%d" % len(stats))
    rows = sorted(stats.items(), key=lambda kv: -kv[1][1])
    for name, (n_mesh, polys, uv) in rows:
        mat = bpy.data.materials.get(name)
        alb = nrm = rgh = False
        base = None
        if mat and mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                img = node.image
                if img.colorspace_settings.name == 'Non-Color':
                    if 'normal' in img.name.lower():
                        nrm = True
                    else:
                        rgh = True
                else:
                    alb = True
            bi = _bsdf_input(mat, 'Base Color')
            if bi is not None and not bi.is_linked:
                c = bi.default_value
                base = "flat(%.2f,%.2f,%.2f)" % (c[0], c[1], c[2])
        span = ""
        if uv[0] < 1e8:
            span = "uv u=[%.1f,%.1f] v=[%.1f,%.1f]" % (uv[0], uv[2], uv[1], uv[3])
        print("MAT %-38s meshes=%-4d polys=%-8d alb=%-5s nrm=%-5s rgh=%-5s %s %s"
              % (name, n_mesh, polys, alb, nrm, rgh, base or "", span))
    print("INSPECT_DONE")


if __name__ == "__main__":
    main()
