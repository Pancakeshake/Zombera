"""Report triangle/quad counts and UV layers for a set of FBX files.

Read-only. Imports each FBX into an empty scene and measures the mesh.

Run:
  blender --background --factory-startup --python <this> -- file1.fbx file2.fbx ...
"""

import sys
import bpy

argv = sys.argv
paths = argv[argv.index("--") + 1:] if "--" in argv else []

print("=" * 78)
print(f"{'file':22s} {'objs':>4s} {'verts':>7s} {'polys':>6s} {'quads':>6s} "
      f"{'tris':>6s} {'uv':>5s} {'uvname':>10s}")
print("=" * 78)

totals = {"tris": 0, "polys": 0}
for p in paths:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    try:
        bpy.ops.import_scene.fbx(filepath=p)
    except Exception as exc:  # noqa: BLE001 - report and continue
        print(f"{p}: IMPORT FAILED {exc}")
        continue

    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    verts = polys = quads = tris = 0
    uvnames = set()
    for o in meshes:
        me = o.data
        verts += len(me.vertices)
        for poly in me.polygons:
            polys += 1
            n = len(poly.vertices)
            if n == 4:
                quads += 1
            tris += max(0, n - 2)
        uvnames.update(lay.name for lay in me.uv_layers)

    name = p.replace("\\", "/").rsplit("/", 1)[-1]
    print(f"{name:22s} {len(meshes):4d} {verts:7d} {polys:6d} {quads:6d} "
          f"{tris:6d} {len(uvnames):5d} {','.join(sorted(uvnames)):>10s}")
    totals["tris"] += tris
    totals["polys"] += polys

    # UV area coverage - how much of the 0..1 atlas the unwrap actually uses
    for o in meshes:
        me = o.data
        if not me.uv_layers:
            continue
        uvs = [0.0] * (len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uvs)
        xs = uvs[0::2]
        ys = uvs[1::2]
        # shoelace area per polygon, normalised to atlas fraction
        area = 0.0
        for poly in me.polygons:
            pts = [me.uv_layers.active.data[li].uv for li in poly.loop_indices]
            for i in range(len(pts)):
                x1, y1 = pts[i]
                x2, y2 = pts[(i + 1) % len(pts)]
                area += x1 * y2 - x2 * y1
        area = abs(area) * 0.5
        print(f"    UV bounds u[{min(xs):.3f},{max(xs):.3f}] "
              f"v[{min(ys):.3f},{max(ys):.3f}]  coverage={area * 100:.1f}% of atlas")

print("=" * 78)
print(f"TOTAL polys={totals['polys']} tris={totals['tris']}")
