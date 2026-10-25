"""Where does the transferred UV layout distort? Reports the worst faces by texel-density ratio.

    blender -b clothes-fit\\gloves\\perfect-glove-uv.blend --python AgentScripts\\glove_uv_report.py
"""

import bpy

for name in ("Swat Gloves_M", "Swat Gloves_F"):
    obj = bpy.data.objects.get(name)
    if obj is None or obj.data.uv_layers.active is None:
        print("SKIP %s" % name, flush=True)
        continue
    uv = obj.data.uv_layers.active
    matrix = obj.matrix_world
    world = [matrix @ v.co for v in obj.data.vertices]
    origin = matrix.translation
    rows = []
    for poly in obj.data.polygons:
        loops = list(poly.loop_indices)
        uvs = [uv.data[loop].uv for loop in loops]
        area_uv = 0.0
        for k in range(1, len(loops) - 1):
            area_uv += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y)
                           - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5
        corners = [world[i] for i in poly.vertices]
        area_3d = 0.0
        for k in range(1, len(corners) - 1):
            area_3d += (corners[k] - corners[0]).cross(corners[k + 1] - corners[0]).length * 0.5
        centre = sum(corners, corners[0] * 0.0) / len(corners)
        rows.append((area_uv, area_3d, centre, poly.index))
    good = [r for r in rows if r[0] > 1e-12 and r[1] > 1e-9]
    density = sorted(r[0] / r[1] for r in good)
    median = density[len(density) // 2]
    zero = sum(1 for r in rows if r[0] <= 1e-12)
    print("%s faces=%d zero_uv_area=%d median_density=%.1f" % (name, len(rows), zero, median), flush=True)
    scored = []
    for area_uv, area_3d, centre, index in good:
        scored.append((area_uv / area_3d / median, area_3d, centre, index))
    scored.sort()
    low = scored[:6]
    high = scored[-6:][::-1]
    for tag, group in (("SQUEEZED", low), ("STRETCHED", high)):
        for ratio, area_3d, centre, index in group:
            print("  %s ratio=%7.2f area3d=%.6f world=(%.3f, %.3f, %.3f) local_dx=%+.3f dz=%+.3f face=%d"
                  % (tag, ratio, area_3d, centre.x, centre.y, centre.z,
                     centre.x - origin.x, centre.z - origin.z, index), flush=True)
    # how much of the total area is in faces worse than 2x either way
    total = sum(r[1] for r in good)
    bad = sum(r[1] for r in good if r[0] / r[1] / median > 2.0 or r[0] / r[1] / median < 0.5)
    print("  area_share_beyond_2x=%.1f%% of %.6f m2" % (100.0 * bad / total, total), flush=True)
