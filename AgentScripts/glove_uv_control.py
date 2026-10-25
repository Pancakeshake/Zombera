import bpy
from mathutils import Vector

def stats(obj):
    uv = obj.data.uv_layers.active
    m = obj.matrix_world
    w = [m @ v.co for v in obj.data.vertices]
    dens = []
    for p in obj.data.polygons:
        uvs = [uv.data[l].uv for l in p.loop_indices]
        au = 0.0
        for k in range(1, len(uvs) - 1):
            au += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y) - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5
        c = [w[i] for i in p.vertices]
        a3 = 0.0
        for k in range(1, len(c) - 1):
            a3 += (c[k] - c[0]).cross(c[k + 1] - c[0]).length * 0.5
        if a3 > 1e-12:
            dens.append((au / a3) if au > 1e-12 else 0.0)
    good = sorted(d for d in dens if d > 0)
    med = good[len(good) // 2]
    ratios = [d / med for d in dens if d > 0]
    ratios.sort()
    off = sum(1 for r in ratios if r < 0.5 or r > 2.0)
    print("CONTROL %-20s faces=%d zero=%d med=%.2f p05=%.2f p50=%.2f p95=%.2f max=%.2f off2x=%.1f%%"
          % (obj.name, len(dens), len(dens) - len(good), med, ratios[len(ratios) // 20],
             ratios[len(ratios) // 2], ratios[len(ratios) * 19 // 20], ratios[-1], 100.0 * off / len(ratios)), flush=True)

for o in bpy.data.objects:
    if o.type == "MESH" and o.name.startswith("Swat Gloves") and o.data.uv_layers.active:
        stats(o)
