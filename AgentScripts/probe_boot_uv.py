"""Is a FITTED boot's UV layout still usable after the placement and anisotropic scale?

The fit only moves vertices, so the UV loops should be untouched - but `plan_separate` scales the sole
0.3752 along and 0.6113 across, which changes the 3D area a fixed UV island covers. A texture can be
perfectly packed and still look wrong if that change is anisotropic. This measures the three things that
answer it, in WORLD space (the fitted object is parented to a 0.01-scale rig, so local units are meaningless):

  density      texels per metre, from sqrt(UV area / world area)
  anisotropy   per-triangle max/min singular value of the UV Jacobian; 1.0 is conformal, 2.0 is a 2:1 stretch
  packing      rasterised atlas coverage and the share of texels claimed by more than one triangle

The source object is measured with the same code as the control. Read-only.

    blender -b <fitted.blend> --python AgentScripts/probe_boot_uv.py -- \
        --boots "Swat Boots_M" --source "Swat Boots" --tex 2048
"""

import argparse
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--source", default="Swat Boots")
p.add_argument("--tex", type=int, default=2048)
p.add_argument("--res", type=int, default=512)
p.add_argument("--worst", type=int, default=6)
opts = p.parse_args(args)


def pct(values, q):
    if not values:
        return 0.0
    ordered = sorted(values)
    return ordered[min(len(ordered) - 1, int(q * (len(ordered) - 1)))]


def weighted_pct(pairs, q):
    """Percentile of (value, weight), weighted by visible AREA rather than by triangle count.

    A boot's retopo has many tiny sliver triangles around the laces; counting them equally lets a
    degenerate triangle with a 3-million-to-one Jacobian set the p95 and says nothing about the surface.
    """
    pairs = [(v, w) for v, w in pairs if w > 0.0]
    if not pairs:
        return 0.0
    pairs.sort(key=lambda pair: pair[0])
    total = sum(w for _v, w in pairs)
    target = q * total
    run = 0.0
    for value, weight in pairs:
        run += weight
        if run >= target:
            return value
    return pairs[-1][0]


def world_mesh(obj):
    """Triangles as (world points, uv points), plus the loop UVs for the atlas checks."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    layer = me.uv_layers.active
    if layer is None:
        ev.to_mesh_clear()
        return None
    verts = [mw @ v.co for v in me.vertices]
    tris = []
    uv_bounds = [1e9, -1e9, 1e9, -1e9]
    outside = 0
    loops = 0
    for poly in me.polygons:
        lis = list(poly.loop_indices)
        uvs = [tuple(layer.data[li].uv) for li in lis]
        for u, v in uvs:
            uv_bounds[0] = min(uv_bounds[0], u)
            uv_bounds[1] = max(uv_bounds[1], u)
            uv_bounds[2] = min(uv_bounds[2], v)
            uv_bounds[3] = max(uv_bounds[3], v)
            loops += 1
            if not (-1e-6 <= u <= 1.0 + 1e-6 and -1e-6 <= v <= 1.0 + 1e-6):
                outside += 1
        vs = list(poly.vertices)
        for k in range(1, len(vs) - 1):
            tris.append((verts[vs[0]], verts[vs[k]], verts[vs[k + 1]],
                         uvs[0], uvs[k], uvs[k + 1]))
    result = {"tris": tris, "uv_bounds": uv_bounds, "outside": outside, "loops": loops,
              "faces": len(me.polygons), "uv_layer": layer.name}
    ev.to_mesh_clear()
    return result


def measures(p0, p1, p2, u0, u1, u2):
    """Density and anisotropy of one triangle's UV Jacobian, in the triangle's own plane."""
    e1 = p1 - p0
    e2 = p2 - p0
    a11 = e1.length
    if a11 < 1e-9:
        return None
    x = e1 / a11
    y = e2 - x * e2.dot(x)
    a22 = y.length
    if a22 < 1e-9:
        return None
    y = y / a22
    a21 = e2.dot(x)
    u1 = Vector((u1[0] - u0[0], u1[1] - u0[1]))
    u2 = Vector((u2[0] - u0[0], u2[1] - u0[1]))
    # J maps 3D plane coordinates (a, b) to UV. Column 0 from e1, column 1 from e2.
    j00, j10 = u1.x / a11, u1.y / a11
    j01 = (u2.x - j00 * a21) / a22
    j11 = (u2.y - j10 * a21) / a22
    # Singular values from J^T J (2x2 symmetric).
    s00 = j00 * j00 + j10 * j10
    s11 = j01 * j01 + j11 * j11
    s01 = j00 * j01 + j10 * j11
    tr = s00 + s11
    det = s00 * s11 - s01 * s01
    disc = max(0.0, tr * tr - 4.0 * det)
    lam_max = 0.5 * (tr + math.sqrt(disc))
    lam_min = 0.5 * (tr - math.sqrt(disc))
    if lam_min <= 1e-18:
        return None
    return math.sqrt(lam_max), math.sqrt(lam_max / lam_min), math.sqrt(abs(det))


def rasterise(tris, res):
    """Coverage and overdraw of the UV triangles on a res x res grid."""
    fill = 0
    over = 0
    owner = [0] * (res * res)
    for _p0, _p1, _p2, u0, u1, u2 in tris:
        ps = [(u0[0] * res, u0[1] * res), (u1[0] * res, u1[1] * res), (u2[0] * res, u2[1] * res)]
        x0 = max(0, int(math.floor(min(q[0] for q in ps))))
        x1 = min(res - 1, int(math.ceil(max(q[0] for q in ps))))
        y0 = max(0, int(math.floor(min(q[1] for q in ps))))
        y1 = min(res - 1, int(math.ceil(max(q[1] for q in ps))))
        ax, ay = ps[0]
        bx, by = ps[1]
        cx, cy = ps[2]
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        for py in range(y0, y1 + 1):
            for px in range(x0, x1 + 1):
                qx, qy = px + 0.5, py + 0.5
                w0 = ((by - cy) * (qx - cx) + (cx - bx) * (qy - cy)) / den
                w1 = ((cy - ay) * (qx - cx) + (ax - cx) * (qy - cy)) / den
                w2 = 1.0 - w0 - w1
                if w0 < -1e-6 or w1 < -1e-6 or w2 < -1e-6:
                    continue
                i = py * res + px
                if owner[i] == 0:
                    fill += 1
                elif owner[i] == 1:
                    over += 1
                if owner[i] < 2:
                    owner[i] += 1
    return fill, over


def report(label, obj):
    data = world_mesh(obj)
    if data is None:
        print("UV %s NO UV LAYER" % label)
        return None
    tris = data["tris"]
    rows = []
    area3d = 0.0
    area_uv = 0.0
    lo = [1e9, 1e9, 1e9]
    hi = [-1e9, -1e9, -1e9]
    for p0, p1, p2, u0, u1, u2 in tris:
        m = measures(p0, p1, p2, u0, u1, u2)
        if m is None:
            continue
        tri_area = 0.5 * (p1 - p0).cross(p2 - p0).length
        uv_area = 0.5 * abs((u1[0] - u0[0]) * (u2[1] - u0[1])
                            - (u1[1] - u0[1]) * (u2[0] - u0[0]))
        rows.append((m, tri_area, uv_area))
        area3d += tri_area
        area_uv += uv_area
        for q in (p0, p1, p2):
            lo[0] = min(lo[0], q.x); lo[1] = min(lo[1], q.y); lo[2] = min(lo[2], q.z)
            hi[0] = max(hi[0], q.x); hi[1] = max(hi[1], q.y); hi[2] = max(hi[2], q.z)
    if not rows:
        print("UV %s no measurable triangles" % label)
        return None
    dens = [m[0] * m[2] * opts.tex for m, _a3, _au in rows]
    anis = [m[1] for m, _a3, _au in rows]
    # Visible-surface metrics: area-weight and ignore sub-mm slivers.
    visible = [(m, a3) for m, a3, _au in rows if a3 >= 1e-6]
    w_dens = [(m[0] * m[2] * opts.tex, a3) for m, a3 in visible]
    w_anis = [(m[1], a3) for m, a3 in visible]
    small = len(rows) - len(visible)
    zero_uv = len(tris) - len(rows)
    fill, over = rasterise(tris, opts.res)
    total = opts.res * opts.res
    b = data["uv_bounds"]
    print("UV %-12s faces=%d tris=%d layer=%r uv_bounds u %.3f..%.3f v %.3f..%.3f outside=%d/%d"
          % (label, data["faces"], len(tris), data["uv_layer"], b[0], b[1], b[2], b[3],
             data["outside"], data["loops"]))
    print("UV %-12s world_area=%.5f m2 uv_area=%.5f  bbox x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f"
          % (label, area3d, area_uv, lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    print("UV %-12s density_tex_per_m p05=%.0f p50=%.0f p95=%.0f spread=%.2fx  "
          "anisotropy p50=%.2f p95=%.2f max=%.2f over2x=%d/%d  zero_uv=%d"
          % (label, pct(dens, 0.05), pct(dens, 0.5), pct(dens, 0.95),
             pct(dens, 0.95) / max(1e-9, pct(dens, 0.05)),
             pct(anis, 0.5), pct(anis, 0.95), max(anis),
             sum(1 for a in anis if a > 2.0), len(anis), zero_uv))
    area_visible = sum(a3 for _m, a3 in visible)
    over_area = sum(a3 for m, a3 in visible if m[1] > 2.0)
    print("UV %-12s VISIBLE area-weighted: density p50=%.0f p95=%.0f  anisotropy p50=%.2f p95=%.2f "
          "over2x=%.1f%% of area  (ignored %d sub-mm triangles)"
          % (label, weighted_pct(w_dens, 0.5), weighted_pct(w_dens, 0.95),
             weighted_pct(w_anis, 0.5), weighted_pct(w_anis, 0.95),
             100.0 * over_area / max(1e-9, area_visible), small))
    print("UV %-12s atlas res=%d coverage=%.1f%%  overdraw=%.2f%% of covered"
          % (label, opts.res, 100.0 * fill / total, 100.0 * over / max(1, fill)))
    worst = sorted([(m[1], m, tri) for (m, a3, _au), tri in zip(rows, tris) if a3 >= 1e-4],
                   key=lambda item: item[0], reverse=True)
    for anis_value, m, tri in worst[:opts.worst]:
        c = (tri[0] + tri[1] + tri[2]) / 3.0
        print("UV_STRETCH %-10s %.2fx  density=%.0f  at=(%+.3f,%+.3f,%+.3f)"
              % (label, anis_value, m[0] * m[2] * opts.tex, c.x, c.y, c.z))
    return {"density": weighted_pct(w_dens, 0.5), "anisotropy": weighted_pct(w_anis, 0.95)}


boots = bpy.data.objects.get(opts.boots)
if boots is None:
    raise SystemExit("no object %r" % opts.boots)
report(opts.boots, boots)
source = bpy.data.objects.get(opts.source) if opts.source else None
if source is not None:
    report(opts.source, source)
else:
    print("UV source %r not in the file" % opts.source)
print("UV_DONE")
